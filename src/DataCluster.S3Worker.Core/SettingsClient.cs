using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

public sealed record SettingsItem(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value_b64")] string ValueB64);

public sealed record SettingsReadItem(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value_b64")] string ValueB64,
    [property: JsonPropertyName("mod_revision")] ulong ModRevision,
    [property: JsonPropertyName("version")] ulong Version);

// Клиент трёх операций настроек канала 3 (spec.md §3.3, arch/etcdnode/07-api.md §2):
// atomарная батч-запись, чтение и удаление по префиксам. Домены ключей
// /s3/clusters/ и /s3worker/ проверяются до HTTP-запроса; семантика значений
// не интерпретируется (её определяет воркер).
public static class SettingsClient
{
    public const string ClustersPrefix = "/s3/clusters/";
    public const string WorkerPrefix = "/s3worker/";
    public const string BucketKey = "/settings/s3worker/bucket";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Ключ записи: ведущий '/', строго внутри домена (корень домена запрещён).
    public static bool IsDomainKey(string? key)
        => key is not null && InDomain(key, out var prefix) && key.Length > prefix.Length;

    // Префикс чтения: ведущий '/', внутри домена (корень допустим), либо точный
    // ключ /settings/s3worker/bucket, записанный EtcdNode при создании воркера.
    public static bool IsDomainPrefix(string? prefix)
        => prefix is not null
           && (InDomain(prefix, out _)
               || string.Equals(prefix, BucketKey, StringComparison.Ordinal));

    // Префикс удаления: только домены воркера, /settings/** не затрагивается.
    public static bool IsDeletePrefix(string? prefix)
        => prefix is not null && InDomain(prefix, out _);

    public static async ValueTask<Result<int>> WriteBatchAsync(
        HttpClient http, string baseUrl,
        IReadOnlyList<(string Key, string Value)> items, CancellationToken ct)
    {
        if (items.Count == 0 || items.Any(item => !IsDomainKey(item.Key)))
            return Result<int>.Failed(new ArgumentException("settings batch has empty or out-of-domain keys"));

        var payload = new
        {
            items = items.Select(item => new SettingsItem(
                item.Key, Convert.ToBase64String(Encoding.UTF8.GetBytes(item.Value)))).ToArray(),
        };
        return await PostAsync(
            http, $"{baseUrl.TrimEnd('/')}/api/s3worker/settings", payload,
            "settings", "written", ct);
    }

    public static async ValueTask<Result<IReadOnlyList<SettingsReadItem>>> ReadAsync(
        HttpClient http, string baseUrl, IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        if (prefixes.Count == 0 || prefixes.Any(p => !IsDomainPrefix(p)))
            return Result<IReadOnlyList<SettingsReadItem>>.Failed(
                new ArgumentException("settings read has empty or out-of-domain prefixes"));

        try
        {
            var body = JsonSerializer.Serialize(new { prefixes }, JsonOptions);
            using var response = await http.PostAsync(
                $"{baseUrl.TrimEnd('/')}/api/s3worker/settings/read",
                new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var status = (int)response.StatusCode;
            if (status == 400)
                return Result<IReadOnlyList<SettingsReadItem>>.Failed(
                    new ApplicationException("settings read rejected: 400"));
            if (!response.IsSuccessStatusCode)
                return Result<IReadOnlyList<SettingsReadItem>>.Failed(
                    new ApplicationException($"settings read unavailable: {status}"));

            var json = await response.Content.ReadAsStringAsync(ct);
            SettingsReadResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<SettingsReadResponse>(json, JsonOptions);
            }
            catch (JsonException)
            {
                return Result<IReadOnlyList<SettingsReadItem>>.Failed(
                    new ApplicationException("settings read response is invalid JSON"));
            }

            if (parsed?.Items is null)
                return Result<IReadOnlyList<SettingsReadItem>>.Failed(
                    new ApplicationException("settings read response is incomplete"));

            return Result<IReadOnlyList<SettingsReadItem>>.Success(parsed.Items);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Result<IReadOnlyList<SettingsReadItem>>.Failed(
                new ApplicationException("settings read request failed", e));
        }
    }

    public static async ValueTask<Result<int>> DeleteAsync(
        HttpClient http, string baseUrl, IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        if (prefixes.Count == 0 || prefixes.Any(p => !IsDeletePrefix(p)))
            return Result<int>.Failed(new ArgumentException("settings delete has empty or out-of-domain prefixes"));

        return await PostAsync(
            http, $"{baseUrl.TrimEnd('/')}/api/s3worker/settings/delete",
            new { prefixes }, "settings delete", "deleted", ct);
    }

    private static async ValueTask<Result<int>> PostAsync(
        HttpClient http, string url, object payload, string operation, string counterField, CancellationToken ct)
    {
        try
        {
            var body = JsonSerializer.Serialize(payload, JsonOptions);
            using var response = await http.PostAsync(
                url, new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var status = (int)response.StatusCode;
            if (status == 400)
                return Result<int>.Failed(new ApplicationException($"{operation} rejected: 400"));
            if (status == 503 || !response.IsSuccessStatusCode)
                return Result<int>.Failed(new ApplicationException($"{operation} unavailable: {status}"));

            var json = await response.Content.ReadAsStringAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty(counterField, out var field)
                    && field.ValueKind == JsonValueKind.Number
                    && field.TryGetInt32(out var count))
                {
                    return Result<int>.Success(count);
                }
            }
            catch (JsonException)
            {
                // Тело ответа (возможно с данными домена) в ошибку и логи не попадает.
            }

            return Result<int>.Failed(new ApplicationException($"{operation} response is invalid JSON"));
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Result<int>.Failed(new ApplicationException($"{operation} request failed", e));
        }
    }

    private static bool InDomain(string value, out string prefix)
    {
        if (value.StartsWith(ClustersPrefix, StringComparison.Ordinal))
        {
            prefix = ClustersPrefix;
            return true;
        }

        if (value.StartsWith(WorkerPrefix, StringComparison.Ordinal))
        {
            prefix = WorkerPrefix;
            return true;
        }

        prefix = string.Empty;
        return false;
    }

    private sealed record SettingsReadResponse(
        [property: JsonPropertyName("items")] IReadOnlyList<SettingsReadItem>? Items);
}
