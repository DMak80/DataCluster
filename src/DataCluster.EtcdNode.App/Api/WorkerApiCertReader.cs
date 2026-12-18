// arch/etcdnode/07-api.md §1, порт ValkeyWorker.App/Api/WorkerApiCertReader.cs (осознанное
// дублирование по паттерну TlsEndpoints).
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api;

// Статус чтения ключа /workers/api_tls/<worker> при старте (arch/etcdnode/07-api.md §1):
// Found — ключ есть и PEM-пара валидна; Missing — ключа нет (env-фоллбек);
// Unreachable — etcd недоступен (env-фоллбек с warning или fail-fast);
// Broken — ключ есть, но JSON/PEM битые (fail-fast: ключ — явное намерение
// оператора, тихий fallback маскирует проблему).
public enum ManagedCertStatus { Found, Missing, Unreachable, Broken }

// Результат чтения managed-серверного серта: PEM-пара при Found, Error — при Broken/Unreachable.
public sealed record ManagedCertRead(ManagedCertStatus Status, string? CertPem, string? KeyPem, string? Error, string? ClientCaPem = null, string? ClientCaKeyPem = null);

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
