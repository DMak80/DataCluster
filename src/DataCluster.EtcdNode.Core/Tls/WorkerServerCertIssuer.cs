using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Tls;

public sealed record WorkerServerCertItem(string Instance, bool Generated, long? UpdatedUnix);

public sealed record WorkerServerCertBatch(
    string Type, bool Generated, IReadOnlyList<WorkerServerCertItem> Items);

public sealed record WorkerServerCertIssuedMaterial(
    string Type, string Instance, string CertPem, string KeyPem, string CaPem, long UpdatedUnix);

public sealed class WorkerServerCertMissingCaException(string message) : Exception(message);

/// <summary>Ядро процесса K (arch/etcdnode/processes/k-worker-server-cert.md):
/// по-контейнерный выпуск, проверка и выдача серверных сертов воркеров.
/// Главный CA (/workers/api_tls/etcdnode: client_ca_pem + client_ca_key_pem)
/// читается из etcd и никому не отдаётся; наружу уходит только публичный
/// client_ca_pem.</summary>
public sealed class WorkerServerCertIssuer(
    IEtcdGateway etcd,
    IReadOnlyList<string> endpoints,
    Func<string, CancellationToken, Task<Result<IReadOnlyList<WorkerContainerInfo>>>> containers,
    TimeProvider time,
    ILogger<WorkerServerCertIssuer> logger)
{
    private const int MaxIssueAttempts = 3;

    /// <summary>Проверка сертов всех атрибутированных контейнеров типа без записи.
    /// Batch.Generated = все ли контейнеры обеспечены валидным сертом
    /// (true при пустом items, false означает необходимость генерации).</summary>
    public async Task<Result<WorkerServerCertBatch>> GetStateAsync(string type, CancellationToken ct)
    {
        var main = await ReadMainCaAsync(ct);
        if (!main.IsSuccess)
            return Result<WorkerServerCertBatch>.Failed(main.Error!);
        if (!TryCreateCa(main.Value.ClientCaPem, out var ca))
            return Result<WorkerServerCertBatch>.Failed(
                new WorkerServerCertMissingCaException("главный CA не парсится"));
        using (ca)
        {
            var listed = await containers(type, ct);
            if (!listed.IsSuccess)
                return Result<WorkerServerCertBatch>.Failed(listed.Error!);
            var now = time.GetUtcNow();
            var items = new List<WorkerServerCertItem>(listed.Value.Count);
            foreach (var container in listed.Value)
            {
                var key = EtcdDomainKeys.WorkerServerCertKey(type, container.Instance);
                var read = await etcd.GetAsync(endpoints[0], key, ct);
                if (!read.IsSuccess)
                    return Result<WorkerServerCertBatch>.Failed(read.Error!);
                var material = read.Value is { } kv ? ApiTlsJson.ParseWorkerServer(kv.Value) : null;
                var valid = IsValid(material, ca!, container.DnsName, now);
                items.Add(new WorkerServerCertItem(
                    container.Instance, valid, valid ? material!.UpdatedUnix : null));
            }

            var sorted = items.OrderBy(i => i.Instance, StringComparer.Ordinal).ToArray();
            return Result<WorkerServerCertBatch>.Success(
                new WorkerServerCertBatch(type, sorted.All(i => i.Generated), sorted));
        }
    }

    /// <summary>Выпуск недостающих/невалидных сертов для всех контейнеров типа.
    /// Принимает любой живой агент: агент сам резолвит клиентский URL лидера
    /// etcd и адресует ему условные txn (/etcd/leader не гейт запроса).
    /// Batch.Generated = был ли хотя бы один выпуск.</summary>
    public async Task<Result<WorkerServerCertBatch>> GenerateAsync(string type, CancellationToken ct)
    {
        var main = await ReadMainCaAsync(ct);
        if (!main.IsSuccess)
            return Result<WorkerServerCertBatch>.Failed(main.Error!);
        var caKey = RequireCaKey(main.Value);
        if (caKey is null)
        {
            logger.LogWarning("выпуск невозможен: в главном ключе отсутствует client_ca_key_pem");
            return Result<WorkerServerCertBatch>.Failed(new WorkerServerCertMissingCaException(
                "выпуск невозможен: отсутствует закрытый материал главного CA"));
        }
        if (!TryCreateCa(main.Value.ClientCaPem, out var ca))
            return Result<WorkerServerCertBatch>.Failed(
                new WorkerServerCertMissingCaException("главный CA не парсится"));
        using (ca)
        {
            var leader = await EtcdLeaderEndpoint.ResolveAsync(etcd, endpoints, ct);
            if (!leader.IsSuccess)
                return Result<WorkerServerCertBatch>.Failed(leader.Error!);
            var leaderUrl = leader.Value;
            var listed = await containers(type, ct);
            if (!listed.IsSuccess)
                return Result<WorkerServerCertBatch>.Failed(listed.Error!);
            var now = time.GetUtcNow();
            var items = new List<WorkerServerCertItem>(listed.Value.Count);
            foreach (var container in listed.Value)
            {
                var issued = await IssueOneAsync(type, container.Instance, container.DnsName,
                    leaderUrl, caKey!, ca!, main.Value.ClientCaPem!, now, ct);
                if (!issued.IsSuccess)
                    return Result<WorkerServerCertBatch>.Failed(issued.Error!);
                if (issued.Value.Generated)
                logger.LogInformation("выпущен серверный серт {Type}/{Instance}", type, container.Instance);
                items.Add(new WorkerServerCertItem(
                    container.Instance, issued.Value.Generated, issued.Value.Material.UpdatedUnix));
            }

            var sorted = items.OrderBy(i => i.Instance, StringComparer.Ordinal).ToArray();
            return Result<WorkerServerCertBatch>.Success(
                new WorkerServerCertBatch(type, sorted.Any(i => i.Generated), sorted));
        }
    }

    /// <summary>Выдача серта своего контейнера по instance: любой живой агент
    /// резолвит лидер-эндпоинт etcd, адресует ему атомарную мутацию
    /// (NotExists / ModRevisionEqual) и отдаёт серт, прочитанный из etcd и
    /// провалидированный. Недоступность/ошибка etcd → Failed (503).</summary>
    public async Task<Result<WorkerServerCertIssuedMaterial>> IssueForWorkerAsync(
        string type, string instance, CancellationToken ct)
    {
        var main = await ReadMainCaAsync(ct);
        if (!main.IsSuccess)
            return Result<WorkerServerCertIssuedMaterial>.Failed(main.Error!);
        var caKey = RequireCaKey(main.Value);
        if (caKey is null)
        {
            logger.LogWarning("выпуск невозможен: в главном ключе отсутствует client_ca_key_pem");
            return Result<WorkerServerCertIssuedMaterial>.Failed(new WorkerServerCertMissingCaException(
                "выпуск невозможен: отсутствует закрытый материал главного CA"));
        }
        if (!TryCreateCa(main.Value.ClientCaPem, out var ca))
            return Result<WorkerServerCertIssuedMaterial>.Failed(
                new WorkerServerCertMissingCaException("главный CA не парсится"));
        using (ca)
        {
            var listed = await containers(type, ct);
            if (!listed.IsSuccess)
                return Result<WorkerServerCertIssuedMaterial>.Failed(listed.Error!);
            var container = listed.Value.FirstOrDefault(
                c => string.Equals(c.Instance, instance, StringComparison.Ordinal));
            if (container is null)
            {
                logger.LogWarning("неизвестный экземпляр воркера {Type}/{Instance}", type, instance);
                return Result<WorkerServerCertIssuedMaterial>.Failed(new ApplicationException(
                    $"неизвестный экземпляр воркера {type}/{instance}"));
            }

            var leader = await EtcdLeaderEndpoint.ResolveAsync(etcd, endpoints, ct);
            if (!leader.IsSuccess)
                return Result<WorkerServerCertIssuedMaterial>.Failed(leader.Error!);
            var now = time.GetUtcNow();
            var issued = await IssueOneAsync(type, instance, container.DnsName,
                leader.Value, caKey!, ca!, main.Value.ClientCaPem!, now, ct);
            return issued.IsSuccess
                ? Result<WorkerServerCertIssuedMaterial>.Success(issued.Value.Material)
                : Result<WorkerServerCertIssuedMaterial>.Failed(issued.Error!);
        }
    }

    /// <summary>Единый путь условного выпуска/чтения одного экземпляра для
    /// панельного POST и выдачи воркеру: все мутации адресуются клиентскому
    /// URL лидера etcd (NotExists / ModRevisionEqual), серт отдаётся только
    /// прочитанным из etcd и провалидированным.</summary>
    private async Task<Result<(bool Generated, WorkerServerCertIssuedMaterial Material)>> IssueOneAsync(
        string type, string instance, string dnsName, string leaderUrl,
        ApiTlsCaMaterial caKey, X509Certificate2 ca, string caPem, DateTimeOffset now, CancellationToken ct)
    {
        var key = EtcdDomainKeys.WorkerServerCertKey(type, instance);
        for (var attempt = 0; attempt < MaxIssueAttempts; attempt++)
        {
            var read = await etcd.GetAsync(leaderUrl, key, ct);
            if (!read.IsSuccess)
                return Result<(bool, WorkerServerCertIssuedMaterial)>.Failed(read.Error!);
            var existing = read.Value is { } kv ? ApiTlsJson.ParseWorkerServer(kv.Value) : null;
            if (IsValid(existing, ca, dnsName, now))
            {
                var current = await ReadValidateAndBuildAsync(
                    type, instance, leaderUrl, key, dnsName, ca, caPem, now, ct);
                return current.IsSuccess
                    ? Result<(bool, WorkerServerCertIssuedMaterial)>.Success((false, current.Value))
                    : Result<(bool, WorkerServerCertIssuedMaterial)>.Failed(current.Error!);
            }

            var (certPem, keyPem) = ApiTlsCertificateFactory.IssueWorkerServer(caKey, dnsName, now);
            var compare = read.Value is { } existingKv
                ? TxnCompare.ModRevisionEqual(key, (long)existingKv.ModRevision)
                : TxnCompare.NotExists(key);
            var txn = await etcd.TxnAsync(leaderUrl,
                TxnRequest.Of([compare],
                    [new TxnOp.Put(key, ApiTlsJson.SerializeWorkerServer(
                        new ApiTlsWorkerServerMaterial(
                            certPem, keyPem, now.ToUnixTimeSeconds(), "etcdnode")), null)]), ct);
            if (!txn.IsSuccess)
                return Result<(bool, WorkerServerCertIssuedMaterial)>.Failed(txn.Error!);
            if (txn.Value.Succeeded)
            {
                var issued = await ReadValidateAndBuildAsync(
                    type, instance, leaderUrl, key, dnsName, ca, caPem, now, ct);
                return issued.IsSuccess
                    ? Result<(bool, WorkerServerCertIssuedMaterial)>.Success((true, issued.Value))
                    : Result<(bool, WorkerServerCertIssuedMaterial)>.Failed(issued.Error!);
            }

            logger.LogDebug("проигрыш сравнения при выпуске серта {Type}/{Instance}, повторное чтение",
                type, instance);
        }

        return Result<(bool, WorkerServerCertIssuedMaterial)>.Failed(new ApplicationException(
            $"не удалось получить валидный серт {type}/{instance} из etcd"));
    }

    private async Task<Result<ApiTlsServerMaterial>> ReadMainCaAsync(CancellationToken ct)
    {
        var read = await etcd.GetAsync(endpoints[0], EtcdDomainKeys.CertKey, ct);
        if (!read.IsSuccess)
            return Result<ApiTlsServerMaterial>.Failed(read.Error!);
        var material = read.Value is { } kv ? ApiTlsJson.ParseServer(kv.Value) : null;
        if (material is null || string.IsNullOrWhiteSpace(material.ClientCaPem))
        {
            logger.LogWarning("выпуск невозможен: главный CA отсутствует либо не парсится");
            return Result<ApiTlsServerMaterial>.Failed(new WorkerServerCertMissingCaException(
                "выпуск невозможен: главный CA отсутствует в etcd"));
        }

        return Result<ApiTlsServerMaterial>.Success(material);
    }

    private async Task<Result<WorkerServerCertIssuedMaterial>> ReadValidateAndBuildAsync(
        string type, string instance, string endpoint, string key, string dnsName,
        X509Certificate2 ca, string caPem, DateTimeOffset now, CancellationToken ct)
    {
        var read = await etcd.GetAsync(endpoint, key, ct);
        if (!read.IsSuccess)
            return Result<WorkerServerCertIssuedMaterial>.Failed(read.Error!);
        var material = read.Value is { } kv ? ApiTlsJson.ParseWorkerServer(kv.Value) : null;
        if (!IsValid(material, ca, dnsName, now))
        {
            logger.LogWarning("серт {Type}/{Instance}, прочитанный из etcd, невалиден", type, instance);
            return Result<WorkerServerCertIssuedMaterial>.Failed(new ApplicationException(
                $"серверный серт {type}/{instance} из etcd невалиден"));
        }

        return Result<WorkerServerCertIssuedMaterial>.Success(new WorkerServerCertIssuedMaterial(
            type, instance, material!.CertPem, material.KeyPem, caPem, material.UpdatedUnix));
    }

    // Закрытый client_ca_key_pem используется только для подписи дочерних
    // сертов внутри агента и никогда не сериализуется в ключ экземпляра.
    private static ApiTlsCaMaterial? RequireCaKey(ApiTlsServerMaterial main)
        => !string.IsNullOrWhiteSpace(main.ClientCaPem)
           && !string.IsNullOrWhiteSpace(main.ClientCaKeyPem)
            ? new ApiTlsCaMaterial(main.ClientCaPem, main.ClientCaKeyPem)
            : null;

    private static bool TryCreateCa(string? caPem, out X509Certificate2? ca)
    {
        try
        {
            ca = X509Certificate2.CreateFromPem(caPem);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ca = null;
            return false;
        }
    }

    private static bool IsValid(
        ApiTlsWorkerServerMaterial? material, X509Certificate2 ca, string dnsName, DateTimeOffset now)
    {
        if (material is null
            || string.IsNullOrWhiteSpace(material.CertPem)
            || string.IsNullOrWhiteSpace(material.KeyPem))
            return false;
        try
        {
            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            return ApiTlsValidator.IsWorkerServer(cert, ca, dnsName, now);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false;
        }
    }
}
