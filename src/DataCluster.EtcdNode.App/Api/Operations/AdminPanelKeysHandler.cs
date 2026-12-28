using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api.Operations;

// Тело POST /api/admin-panel/keys (arch/etcdnode/07-api.md §2 «Тела операций»):
// {"prefixes":[...]} — точные префиксы чтения.
public sealed record AdminPanelKeysRequest(
    [property: JsonPropertyName("prefixes")] JsonElement[]? Prefixes);

// 400: нет/пустой список, пустой/null/нестроковый элемент или префикс без ведущего '/'.
public sealed class AdminPanelKeysValidationException(string message) : Exception(message);

// Ответ POST /api/admin-panel/keys: {"items":[...]} (07-api.md §2).
public sealed record AdminPanelKeysResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<AdminPanelKeyItem> Items);

// Элемент ответа: значение (key/value_b64/mod_revision/version) либо ошибка
// redaction (key/error без значения и метаданных). Null-поля не сериализуются.
public sealed record AdminPanelKeyItem(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value_b64")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ValueB64,
    [property: JsonPropertyName("mod_revision")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ModRevision,
    [property: JsonPropertyName("version")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? Version,
    [property: JsonPropertyName("error")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error);

/// <summary>POST /api/admin-panel/keys (arch/etcdnode/07-api.md §2,
/// 09-api-sections.md §5): валидация префиксов → фильтр политики → чтение
/// локального etcd через gateway агента с кредами → дедупликация по ключу
/// и порядок Ordinal → redaction секретов по JSON-полям → элементы
/// value_b64/mod_revision/version либо error. Ошибка любого чтения — Failed
/// (503 в ApiModule).</summary>
public sealed class AdminPanelKeysHandler(
    IEtcdGateway gateway,
    AdminPanelKeyPolicy policy)
{
    private static readonly JsonSerializerOptions RedactedJson = new()
    {
        WriteIndented = false,
    };

    public async Task<Result<AdminPanelKeysResponse>> HandleAsync(
        AdminPanelKeysRequest request, CancellationToken ct)
    {
        if (request.Prefixes is not { Length: > 0 } requested)
            return Result<AdminPanelKeysResponse>.Failed(new AdminPanelKeysValidationException(
                "prefixes must be a non-empty array"));

        var prefixes = new List<string>();
        foreach (var element in requested)
        {
            if (element.ValueKind != JsonValueKind.String)
                return Result<AdminPanelKeysResponse>.Failed(new AdminPanelKeysValidationException(
                    "each prefix must be a non-empty string starting with '/'"));
            var raw = element.GetString();
            if (string.IsNullOrEmpty(raw) || raw[0] != '/')
                return Result<AdminPanelKeysResponse>.Failed(new AdminPanelKeysValidationException(
                    "each prefix must be a non-empty string starting with '/'"));
            if (policy.IsAllowed(raw) && !prefixes.Contains(raw))
                prefixes.Add(raw);
        }

        var byKey = new SortedDictionary<string, Kv>(StringComparer.Ordinal);
        foreach (var prefix in prefixes)
        {
            var range = await gateway.RangeAsync(EtcdDomainKeys.LocalEndpoint, prefix, ct);
            if (!range.IsSuccess)
                return Result<AdminPanelKeysResponse>.Failed(range.Error!);
            foreach (var kv in range.Value)
                byKey[kv.Key] = kv;
        }

        var items = new List<AdminPanelKeyItem>(byKey.Count);
        foreach (var kv in byKey.Values)
        {
            if (TryRedact(kv.Key, kv.Value, out var redacted, out var error))
            {
                items.Add(new AdminPanelKeyItem(
                    kv.Key,
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(redacted)),
                    kv.ModRevision,
                    kv.Version,
                    null));
            }
            else
            {
                items.Add(new AdminPanelKeyItem(kv.Key, null, null, null, error));
            }
        }

        return Result<AdminPanelKeysResponse>.Success(new AdminPanelKeysResponse(items));
    }

    // Redaction по JSON-полям значения (09-api-sections.md §5): серверный серт —
    // key_pem/client_ca_key_pem; чужой клиентский серт — key_pem; все серверные
    // серты под префиксом /workers/api_tls/servers/ (по-контейнерные
    // /workers/api_tls/servers/<type>/<instance>, включая
    // /workers/api_tls/servers/etcdnode/<name>) — key_pem; свой серт панели
    // (clients/adminpanel) не редактируется. Не-JSON-объект по префиксам с
    // redaction (в т.ч. битый JSON) → {"key","error"} без value_b64,
    // mod_revision, version. Несекретное значение возвращается как есть
    // (в т.ч. невалидный JSON — raw base64).
    private static bool TryRedact(
        string key, string value, out string redacted, out string? error)
    {
        if (key.StartsWith("/settings/s3worker/etcd-backup/", StringComparison.Ordinal))
        {
            redacted = string.Empty;
            error = "value is redacted";
            return false;
        }

        string[]? forbidden = key switch
        {
            EtcdDomainKeys.CertKey => new[] { "key_pem", "client_ca_key_pem" },
            "/workers/api_tls/clients/adminpanel" => null,
            var k when k.StartsWith("/workers/api_tls/clients/", StringComparison.Ordinal)
                => new[] { "key_pem" },
            var k when k.StartsWith(EtcdDomainKeys.WorkerServerCertPrefix, StringComparison.Ordinal)
                => new[] { "key_pem" },
            _ => null,
        };
        if (forbidden is null)
        {
            redacted = value;
            error = null;
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(value);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                redacted = string.Empty;
                error = "value is not a JSON object; redaction required";
                return false;
            }

            var kept = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!forbidden.Contains(property.Name, StringComparer.Ordinal))
                    kept[property.Name] = property.Value.Clone();
            }
            redacted = JsonSerializer.Serialize(kept, RedactedJson);
            error = null;
            return true;
        }
        catch (JsonException)
        {
            redacted = string.Empty;
            error = "value is not a JSON object; redaction required";
            return false;
        }
    }
}
