// arch/etcdnode/07-api.md §1, §3, порт ValkeyWorker.App/Api/WorkerApiCertReader.cs
// (осознанное дублирование по паттерну TlsEndpoints).
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api;

// Статус чтения ключа /workers/api_tls/<worker> при старте (arch/etcdnode/07-api.md §1):
// Found — ключ есть и PEM-пара валидна; Missing — ключа нет (env-фоллбек);
// Unreachable — etcd недоступен (env-фоллбек с warning или fail-fast);
// Broken — ключ есть, но JSON/PEM битые (fail-fast: ключ — явное намерение
// оператора, тихий fallback маскирует проблему).
public enum ManagedCertStatus { Found, Missing, Unreachable, Broken }

// Результат чтения managed-серверного серта: PEM-пара при Found, Error — при Broken/Unreachable,
// Key — прочитанный ключ etcd (для диагностики fail-fast managed-узла).
public sealed record ManagedCertRead(ManagedCertStatus Status, string? CertPem, string? KeyPem, string? Error, string? ClientCaPem = null, string? ClientCaKeyPem = null, string? Key = null);

// Ридер ключа /workers/api_tls/etcdnode ДО поднятия Kestrel (arch/etcdnode/07-api.md §1):
// одиночный /v3/kv/range к первому живому endpoint (формат gateway — EtcdGateway).
// Ключ пишут seed на bootstrap и лидер EtcdNode при перевыпуске; агент только читает.
public static class WorkerApiCertReader
{
    public const string KeyPrefix = "/workers/api_tls/";

    // Перегрузка для тестируемого HttpClient (юнит-тесты ключа/формата запроса).
    public static Task<ManagedCertRead> ReadAsync(
        HttpClient http, string endpoint, string worker, CancellationToken ct)
        => ReadCoreAsync(http, [endpoint], worker, ct);

    // Перебор endpoints по одному (failover): первый ответивший выигрывает.
    public static Task<ManagedCertRead> ReadAsync(string[] endpoints, string worker, CancellationToken ct)
        => ReadAsync(endpoints, worker, ct, handler: null);

    internal static async Task<ManagedCertRead> ReadAsync(
        string[] endpoints, string worker, CancellationToken ct, HttpMessageHandler? handler)
    {
        // using var в async-методе освобождает HttpClient ПОСЛЕ завершения
        // ReadCoreAsync (await), а не при возврате Task.
        using var http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(3) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        return await ReadCoreAsync(http, endpoints, worker, ct);
    }

    private static async Task<ManagedCertRead> ReadCoreAsync(
        HttpClient http, string[] endpoints, string worker, CancellationToken ct)
    {
        var gateway = new EtcdGateway(http);
        string? lastError = null;
        foreach (var endpoint in endpoints)
        {
            var result = await gateway.GetAsync(endpoint, KeyPrefix + worker, ct);
            if (!result.IsSuccess)
            {
                lastError = result.Error?.Message;
                continue;
            }

            if (result.Value is null)
                return new(ManagedCertStatus.Missing, null, null, null);
            try
            {
                var (certPem, keyPem, clientCaPem, clientCaKeyPem) = ParsePayload(result.Value.Value);
                // PEM обязан быть валидной парой — проверяем сразу (fail-fast старта).
                using var _ = CreateCertPair(certPem, keyPem);
                return new(ManagedCertStatus.Found, certPem, keyPem, null, clientCaPem, clientCaKeyPem);
            }
            catch (Exception e)
            {
                return new(ManagedCertStatus.Broken, null, null, e.Message);
            }
        }

        return new(ManagedCertStatus.Unreachable, null, null,
            lastError ?? "endpoints are not configured");
    }

    // Чтение серверного серта managed-узла по имени (arch/etcdnode/07-api.md §3,
    // arch/etcdnode/processes/l-etcdnode-server-cert.md §3): ключ узла и публичный
    // client_ca_pem общего ключа; фоллбэка на общий серт нет.
    public static Task<ManagedCertRead> ReadNodeServerCertAsync(
        string[] endpoints, string nodeName, CancellationToken ct)
        => ReadNodeServerCertAsync(endpoints, nodeName, ct, handler: null);

    // Чтение постоянного серта после получения пароля (EtcdCredentialStore из DI
    // Program.cs): gateway с кредами шлёт Authorization (/v3/auth/authenticate →
    // токен), без кредов при включённом auth /v3/kv/range вернул бы auth-ошибку.
    public static Task<ManagedCertRead> ReadNodeServerCertAsync(
        string[] endpoints, string nodeName, EtcdCredentialStore credentials, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        return ReadNodeServerCertCoreAsync(endpoints, nodeName, ct, handler: null, credentials);
    }

    // Перегрузка для тестируемого HttpClient (юнит-тесты формата ключа и валидации).
    internal static async Task<ManagedCertRead> ReadNodeServerCertAsync(
        string[] endpoints, string nodeName, CancellationToken ct, HttpMessageHandler? handler)
        => await ReadNodeServerCertCoreAsync(endpoints, nodeName, ct, handler, credentials: null);

    private static async Task<ManagedCertRead> ReadNodeServerCertCoreAsync(
        string[] endpoints, string nodeName, CancellationToken ct,
        HttpMessageHandler? handler, EtcdCredentialStore? credentials)
    {
        var nodeKey = EtcdDomainKeys.NodeServerCertKey(nodeName);
        using var http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(3) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        var gateway = new EtcdGateway(http, credentials);

        var nodeRead = await ReadFailoverAsync(gateway, endpoints, nodeKey, ct);
        if (!nodeRead.Reached)
            return new(ManagedCertStatus.Unreachable, null, null, nodeRead.Error, Key: nodeKey);
        if (nodeRead.Value is null)
            return new(ManagedCertStatus.Missing, null, null, null, Key: nodeKey);

        string certPem, keyPem;
        try
        {
            (certPem, keyPem) = ParseNodePayload(nodeRead.Value);
        }
        catch (Exception e)
        {
            return new(ManagedCertStatus.Broken, null, null, e.Message, Key: nodeKey);
        }

        // Публичный CA читается из общего ключа; закрытые поля оттуда не берём.
        var caRead = await ReadFailoverAsync(gateway, endpoints, EtcdDomainKeys.CertKey, ct);
        if (!caRead.Reached || caRead.Value is null)
            return new(ManagedCertStatus.Broken, null, null,
                caRead.Error ?? $"client_ca_pem is absent in {EtcdDomainKeys.CertKey}", Key: nodeKey);

        string? clientCaPem;
        try
        {
            (_, _, clientCaPem, _) = ParsePayload(caRead.Value);
        }
        catch (Exception e)
        {
            return new(ManagedCertStatus.Broken, null, null, e.Message, Key: nodeKey);
        }
        if (string.IsNullOrWhiteSpace(clientCaPem))
            return new(ManagedCertStatus.Broken, null, null,
                $"client_ca_pem is absent in {EtcdDomainKeys.CertKey}", Key: nodeKey);

        try
        {
            using var cert = X509Certificate2.CreateFromPem(certPem, keyPem);
            using var ca = X509Certificate2.CreateFromPem(clientCaPem);
            // IsServer не проверяет CN — точное совпадение обязательно, иначе
            // серт одного managed-узла проходит валидацию для другого.
            var valid = ApiTlsValidator.IsServer(
                cert, ca, [nodeName, "localhost", "host.docker.internal"],
                [IPAddress.Parse("127.0.0.1")], DateTimeOffset.UtcNow)
                && HasExactCn(cert, nodeName);
            if (!valid)
                return new(ManagedCertStatus.Broken, null, null,
                    "node server certificate is invalid (CN/SAN/EKU/chain/expiry)", Key: nodeKey);
        }
        catch (Exception e)
        {
            return new(ManagedCertStatus.Broken, null, null, e.Message, Key: nodeKey);
        }

        return new(ManagedCertStatus.Found, certPem, keyPem, null, clientCaPem, null, nodeKey);
    }

    // Failover по endpoints: первый ответивший выигрывает; Reached=false означает,
    // что все endpoint-ы отказали (Unreachable), а не отсутствие ключа (Missing).
    private static async Task<(bool Reached, string? Value, string? Error)> ReadFailoverAsync(
        EtcdGateway gateway, string[] endpoints, string key, CancellationToken ct)
    {
        string? lastError = null;
        foreach (var endpoint in endpoints)
        {
            var result = await gateway.GetAsync(endpoint, key, ct);
            if (!result.IsSuccess)
            {
                lastError = result.Error?.Message;
                continue;
            }

            return (true, result.Value?.Value, null);
        }

        return (false, null, lastError ?? "endpoints are not configured");
    }

    // Строгий формат ключа managed-узла: ровно {cert_pem, key_pem, updated_unix,
    // updated_by}, CA-поля не копируются (arch/etcdnode/00-etcd-contract.md §1).
    private static (string CertPem, string KeyPem) ParseNodePayload(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new ApplicationException("node server cert value must be JSON {cert_pem, key_pem, updated_unix, updated_by}", e);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ApplicationException("node server cert value must be JSON {cert_pem, key_pem, updated_unix, updated_by}");
            var count = 0;
            foreach (var _ in root.EnumerateObject())
                count++;
            if (count != 4
                || !root.TryGetProperty("cert_pem", out var cert)
                || cert.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("key_pem", out var key)
                || key.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("updated_unix", out var updated)
                || updated.ValueKind != JsonValueKind.Number
                || !updated.TryGetInt64(out _)
                || !root.TryGetProperty("updated_by", out var by)
                || by.ValueKind != JsonValueKind.String)
                throw new ApplicationException("node server cert value must be JSON {cert_pem, key_pem, updated_unix, updated_by}");
            return (cert.GetString()!, key.GetString()!);
        }
    }

    // Точное совпадение CN=<nodeName>: запрещено принимать чужой CN.
    private static bool HasExactCn(X509Certificate2 cert, string nodeName)
        => cert.Subject.Split(',')
            .Select(part => part.Trim())
            .Any(part => string.Equals(part, $"CN={nodeName}", StringComparison.Ordinal));

    // JSON {cert_pem, key_pem, client_ca_pem?, client_ca_key_pem?} → пара +
    // опциональные CA-поля клиентских сертов (поля опциональны — ключ без них
    // валиден, arch/etcdnode/00-etcd-contract.md §1); битый JSON/отсутствие
    // обязательных полей — исключение.
    public static (string CertPem, string KeyPem, string? ClientCaPem, string? ClientCaKeyPem)
        ParsePayload(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("cert_pem", out var cert)
            || cert.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("key_pem", out var key)
            || key.ValueKind != JsonValueKind.String)
            throw new ApplicationException("key value must be JSON {cert_pem, key_pem}");
        string? clientCa = ReadOptionalPem(root, "client_ca_pem");
        string? clientCaKey = ReadOptionalPem(root, "client_ca_key_pem");
        return (cert.GetString()!, key.GetString()!, clientCa, clientCaKey);
    }

    // Опциональное поле: отсутствует — null; есть, но не строка — битый ключ
    // (fail-fast старта, arch/etcdnode/07-api.md §3).
    private static string? ReadOptionalPem(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
            return null;
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new ApplicationException($"optional field {name} must be a string");
    }

    private static X509Certificate2 CreateCertPair(string certPem, string keyPem)
        => X509Certificate2.CreateFromPem(certPem, keyPem);
}
