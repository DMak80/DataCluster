using System.Text.Json;

namespace DataCluster.EtcdNode.Core.Tls;

/// <summary>Материал серверного ключа /workers/api_tls/etcdnode
/// (arch/etcdnode/00-etcd-contract.md §1). CA-поля опциональны.</summary>
public sealed record ApiTlsServerMaterial(
    string CertPem,
    string KeyPem,
    string? ClientCaPem,
    string? ClientCaKeyPem,
    long UpdatedUnix,
    string UpdatedBy);

/// <summary>Клиентский серт сервиса /workers/api_tls/clients/&lt;name&gt;.
/// (arch/etcdnode/00-etcd-contract.md §3.5).</summary>
public sealed record ApiTlsClientMaterial(
    string CertPem,
    string KeyPem,
    long UpdatedUnix,
    string UpdatedBy);

/// <summary>Материал серверного серта одного контейнера воркера
/// /workers/api_tls/servers/&lt;type&gt;/&lt;instance&gt; (без CA-полей).</summary>
public sealed record ApiTlsWorkerServerMaterial(
    string CertPem,
    string KeyPem,
    long UpdatedUnix,
    string UpdatedBy);

/// <summary>JSON-формат ключей API TLS: толерантный parse, строгие
/// обязательные поля, опциональные CA-поля не сериализуются.</summary>
public static class ApiTlsJson
{
    public static ApiTlsServerMaterial? ParseServer(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("cert_pem", out var cert) != true
                || cert.ValueKind != JsonValueKind.String
                || root.TryGetProperty("key_pem", out var key) != true
                || key.ValueKind != JsonValueKind.String)
                return null;

            return new ApiTlsServerMaterial(
                cert.GetString()!,
                key.GetString()!,
                OptionalString(root, "client_ca_pem"),
                OptionalString(root, "client_ca_key_pem"),
                root.TryGetProperty("updated_unix", out var updated) && updated.ValueKind == JsonValueKind.Number
                    ? updated.GetInt64()
                    : 0,
                root.TryGetProperty("updated_by", out var by) && by.ValueKind == JsonValueKind.String
                    ? by.GetString() ?? ""
                    : "");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string SerializeServer(ApiTlsServerMaterial material)
    {
        var fields = new List<string>
        {
            $"\"cert_pem\":{JsonString(material.CertPem)}",
            $"\"key_pem\":{JsonString(material.KeyPem)}",
        };
        if (!string.IsNullOrWhiteSpace(material.ClientCaPem))
            fields.Add($"\"client_ca_pem\":{JsonString(material.ClientCaPem!)}");
        if (!string.IsNullOrWhiteSpace(material.ClientCaKeyPem))
            fields.Add($"\"client_ca_key_pem\":{JsonString(material.ClientCaKeyPem!)}");
        fields.Add($"\"updated_unix\":{material.UpdatedUnix}");
        fields.Add($"\"updated_by\":{JsonString(material.UpdatedBy)}");
        return "{" + string.Join(",", fields) + "}";
    }

    public static ApiTlsClientMaterial? ParseClient(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("cert_pem", out var cert) != true
                || cert.ValueKind != JsonValueKind.String
                || root.TryGetProperty("key_pem", out var key) != true
                || key.ValueKind != JsonValueKind.String)
                return null;

            return new ApiTlsClientMaterial(
                cert.GetString()!,
                key.GetString()!,
                root.TryGetProperty("updated_unix", out var updated) && updated.ValueKind == JsonValueKind.Number
                    ? updated.GetInt64()
                    : 0,
                root.TryGetProperty("updated_by", out var by) && by.ValueKind == JsonValueKind.String
                    ? by.GetString() ?? ""
                    : "");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string SerializeClient(ApiTlsClientMaterial material)
        => $$"""{"cert_pem":{{JsonString(material.CertPem)}},"key_pem":{{JsonString(material.KeyPem)}},"updated_unix":{{material.UpdatedUnix}},"updated_by":{{JsonString(material.UpdatedBy)}}}""";

    /// <summary>Толерантный parse записи /workers/api_tls/servers/&lt;type&gt;/&lt;instance&gt;
    /// (битый/неполный JSON → null).</summary>
    public static ApiTlsWorkerServerMaterial? ParseWorkerServer(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("cert_pem", out var cert) != true
                || cert.ValueKind != JsonValueKind.String
                || root.TryGetProperty("key_pem", out var key) != true
                || key.ValueKind != JsonValueKind.String)
                return null;

            return new ApiTlsWorkerServerMaterial(
                cert.GetString()!,
                key.GetString()!,
                root.TryGetProperty("updated_unix", out var updated) && updated.ValueKind == JsonValueKind.Number
                    && updated.TryGetInt64(out var updatedValue)
                    ? updatedValue
                    : 0,
                root.TryGetProperty("updated_by", out var by) && by.ValueKind == JsonValueKind.String
                    ? by.GetString() ?? ""
                    : "");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string SerializeWorkerServer(ApiTlsWorkerServerMaterial material)
        => $$"""{"cert_pem":{{JsonString(material.CertPem)}},"key_pem":{{JsonString(material.KeyPem)}},"updated_unix":{{material.UpdatedUnix}},"updated_by":{{JsonString(material.UpdatedBy)}}}""";

    private static string? OptionalString(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string JsonString(string value)
        => JsonSerializer.Serialize(value);
}
