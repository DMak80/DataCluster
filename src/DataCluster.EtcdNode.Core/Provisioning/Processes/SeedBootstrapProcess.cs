using System.Security.Cryptography;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Итог фазы member check: в списке есть другие члены (отличный от seed).
/// Задача автомата аутентификации (g §2 MEMBER_CHECK): другие члены есть →
/// GRACEFUL_STOP; seed один → BOOTSTRAP_AUTH/BOOTSTRAP_WRITE.</summary>
public sealed record SeedMemberCheckResult(bool OthersPresent);

/// <summary>Bootstrap-запись конфигурации seed'ом ДО автомата вывода
/// (d-seed-lifecycle §0): ETCD_STARTING → MEMBER_CHECK → BOOTSTRAP_WRITE.
/// Member check строго до любых записей; запись — только ОТСУТСТВУЮЩИХ
/// ключей /settings/** (SettingsStore), /settings/s3worker/etcd-backup/{accesskey,secretkey}
/// (d-seed-lifecycle.md §0), /workers/api_tls/etcdnode,
/// /workers/api_tls/clients/etcdnode (внутренний клиентский серт —
/// 00-etcd-contract.md §1/§5, 09-api-sections.md §3) и /etcd/config (гард
/// version==0). Существующие ключи не перезаписываются; частичный успех
/// допустим. Конфигурация seed'а — только env (значения готовит вызывающий,
/// App). Фазы вынесены для автомата аутентификации EtcdAuthProcess (задача
/// 2/5, g §2): <see cref="CheckMembersAsync"/> — MEMBER_CHECK,
/// <see cref="WriteMissingAsync"/> — BOOTSTRAP_WRITE. Синхронная обёртка
/// ExecuteAsync удалена (задача 6): бутстрап ведёт EtcdAuthProcess через эти
/// делегаты; GRACEFUL_STOP self-stop — на стороне EtcdAuthProcess.</summary>
public sealed class SeedBootstrapProcess(
    IEtcdGateway gateway,
    string endpoint,
    IReadOnlyDictionary<string, string> settings,
    string? apiCertJson,
    int? declaredNodes,
    long createdUnix,
    ApiTlsCaMaterial? caMaterial = null,
    ILogger<SeedBootstrapProcess>? logger = null)
{
    /// <summary>Фактический installation ID из /settings/etcdnode/installationId
    /// после bootstrap-записи: при повторном seed с сохранёнными данными
    /// перенимается существующий ключ; null — отсутствует/невалиден
    /// (bootstrap не падает, добавление fail-closed — 00-etcd-contract.md §5).</summary>
    public ushort? InstallationId { get; private set; }

    /// <summary>Фаза MEMBER_CHECK (g §2): чтение member list ДО любых записей.
    /// Другие члены есть — OthersPresent=true (вызывающий исполняет GRACEFUL_STOP;
    /// здесь НЕ пишется ничего). Ошибка чтения — Failed (автомат остаётся в
    /// состоянии, повтор на следующем тике).</summary>
    public async Task<Result<SeedMemberCheckResult>> CheckMembersAsync(CancellationToken ct)
    {
        var members = await gateway.MemberListAsync(endpoint, ct);
        if (!members.IsSuccess)
            return Result<SeedMemberCheckResult>.Failed(members.Error!);
        var seedMember = SeedLifecycleRules.FindSeed(members.Value);
        var others = members.Value.Any(m => !ReferenceEquals(m, seedMember));
        return Result<SeedMemberCheckResult>.Success(new SeedMemberCheckResult(others));
    }

    /// <summary>Фаза BOOTSTRAP_WRITE (g §2): запись ТОЛЬКО отсутствующих ключей —
    /// /settings/** (SettingsStore), API-серт (<see cref="EtcdDomainKeys.CertKey"/>),
    /// внутренний клиентский серт <see cref="EtcdDomainKeys.ClientCertKey"/>,
    /// декларация /etcd/config (гард version==0). Идемпотентна (txn NotExists):
    /// существующие ключи не перезаписываются, повторный вызов дописывает только
    /// отсутствующие. Возвращает число записанных ключей /settings/**.</summary>
    public async Task<Result<int>> WriteMissingAsync(CancellationToken ct)
    {
        var written = await SettingsStore.WriteMissingAsync(gateway, endpoint, settings, ct);
        if (!written.IsSuccess)
            return Result<int>.Failed(written.Error!);

        // Installation ID (00-etcd-contract.md §5): перенимаем фактическое
        // значение после идемпотентной записи. Отсутствие/невалидность ключа
        // НЕ делает bootstrap Failed (fail-closed выполняется в AddAsync).
        var installation = await gateway.GetAsync(endpoint, SettingsKeys.InstallationId, ct);
        if (!installation.IsSuccess)
            return Result<int>.Failed(installation.Error!);
        if (EtcdNodeName.TryParseInstallationId(installation.Value?.Value, out var installationId))
            InstallationId = installationId;
        else
        {
            InstallationId = null;
            logger?.LogWarning(
                "seed bootstrap: /settings/etcdnode/installationId отсутствует или невалиден — "
                + "добавление членов fail-closed до явной правки ключа оператором (00 §5)");
        }

        // Сертификат API: ключа нет — запись (существующий не перезаписывается).
        if (apiCertJson is { Length: > 0 } certJson)
        {
            var certTxn = await gateway.TxnAsync(
                endpoint,
                TxnRequest.Of(
                    [TxnCompare.NotExists(EtcdDomainKeys.CertKey)],
                    [new TxnOp.Put(EtcdDomainKeys.CertKey, certJson, null)]),
                ct);
            if (!certTxn.IsSuccess)
                return Result<int>.Failed(certTxn.Error!);
        }

        // Внутренний клиентский серт /workers/api_tls/clients/etcdnode
        // (00-etcd-contract.md §1/§5, 09-api-sections.md §3): ключа нет — выпуск
        // CN etcdnode (EKU clientAuth, срок 3650 дней) из CA-материала; нет
        // CA-ключа — пропуск ключа + лог, работа продолжается (g §5: лидер
        // довыпустит позже или передаст через env).
        var clientCert = await WriteMissingClientCertAsync(ct);
        if (!clientCert.IsSuccess)
            return Result<int>.Failed(clientCert.Error!);

        // Декларация /etcd/config: единственная запись, гард version == 0.
        if (declaredNodes is { } nodes)
        {
            var cfgTxn = await gateway.TxnAsync(
                endpoint,
                TxnRequest.Of(
                    [TxnCompare.NotExists(EtcdDomainKeys.ConfigKey)],
                    [new TxnOp.Put(EtcdDomainKeys.ConfigKey, EtcdConfigJson.Serialize(nodes, createdUnix), null)]),
                ct);
            if (!cfgTxn.IsSuccess)
                return Result<int>.Failed(cfgTxn.Error!);
        }

        // Спец-пара etcd-backup кластера S3Worker (d-seed-lifecycle.md §0):
        // два независимых 16-байтовых CSPRNG-секрета в hex, txn NotExists,
        // без перезаписи и без логов. Если значения пришли в settings
        // (BuildSeedSettings), они уже записаны SettingsStore тем же условием.
        var pair = await WriteMissingEtcdBackupPairAsync(ct);
        if (!pair.IsSuccess)
            return Result<int>.Failed(pair.Error!);

        return written;
    }

    /// <summary>Генерация и txn-запись по отсутствию двух ключей спец-пары
    /// /settings/s3worker/etcd-backup/{accesskey,secretkey} (d §0).</summary>
    private async Task<Result> WriteMissingEtcdBackupPairAsync(CancellationToken ct)
    {
        string[] keys =
        [
            SettingsKeys.S3WorkerEtcdBackupAccessKey,
            SettingsKeys.S3WorkerEtcdBackupSecretKey,
        ];
        foreach (var key in keys)
        {
            var value = settings.TryGetValue(key, out var preset)
                ? preset
                : Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            var txn = await gateway.TxnAsync(
                endpoint,
                TxnRequest.Of(
                    [TxnCompare.NotExists(key)],
                    [new TxnOp.Put(key, value, null)]),
                ct);
            if (!txn.IsSuccess)
                return Result.Failed(txn.Error!);
        }

        return Result.Success();
    }

    /// <summary>Запись внутреннего клиентского серта
    /// /workers/api_tls/clients/etcdnode (00 §1): ключа нет — выпуск CN etcdnode
    /// из CA-материала (сначала env, затем уже записанный JSON-ключ
    /// /workers/api_tls/etcdnode); CA-материала нет — пропуск + лог (g §5).</summary>
    private async Task<Result> WriteMissingClientCertAsync(CancellationToken ct)
    {
        var existing = await gateway.GetAsync(endpoint, EtcdDomainKeys.ClientCertKey, ct);
        if (!existing.IsSuccess)
            return Result.Failed(existing.Error!);
        if (existing.Value is not null)
            return Result.Success(); // ключ есть — никогда не перезаписываем.

        var ca = caMaterial ?? await ReadCaMaterialFromWrittenKeyAsync(ct);
        if (ca is null)
        {
            logger?.LogWarning(
                "seed bootstrap: нет CA-материала для внутреннего клиентского серта "
                + "/workers/api_tls/clients/etcdnode — ключ пропущен (g §5: лидер довыпустит)");
            return Result.Success();
        }

        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(
            ca, "etcdnode", DateTimeOffset.FromUnixTimeSeconds(createdUnix));
        var json = "{\"cert_pem\":" + JsonEncoded(certPem)
                   + ",\"key_pem\":" + JsonEncoded(keyPem)
                   + ",\"updated_unix\":" + createdUnix
                   + ",\"updated_by\":\"etcdnode\"}";
        var txn = await gateway.TxnAsync(
            endpoint,
            TxnRequest.Of(
                [TxnCompare.NotExists(EtcdDomainKeys.ClientCertKey)],
                [new TxnOp.Put(EtcdDomainKeys.ClientCertKey, json, null)]),
            ct);
        return txn.IsSuccess ? Result.Success() : Result.Failed(txn.Error!);
    }

    /// <summary>CA-материал из уже записанного JSON-ключа
    /// /workers/api_tls/etcdnode (client_ca_pem + client_ca_key_pem); ключа нет,
    /// полей нет или JSON битый — null (пропуск выпуска, бутстрап не падает).</summary>
    private async Task<ApiTlsCaMaterial?> ReadCaMaterialFromWrittenKeyAsync(CancellationToken ct)
    {
        var existing = await gateway.GetAsync(endpoint, EtcdDomainKeys.CertKey, ct);
        if (!existing.IsSuccess || existing.Value is null)
            return null;
        try
        {
            using var doc = JsonDocument.Parse(existing.Value.Value);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            var caPem = GetNonEmptyString(doc.RootElement, "client_ca_pem");
            var caKeyPem = GetNonEmptyString(doc.RootElement, "client_ca_key_pem");
            return caPem is not null && caKeyPem is not null
                ? new ApiTlsCaMaterial(caPem, caKeyPem)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? GetNonEmptyString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            && prop.GetString() is { Length: > 0 } value
                ? value
                : null;

    private static string JsonEncoded(string value)
        => JsonSerializer.Serialize(value);
}
