using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.Etcd.Parsing;

/// <summary>Результат разбора ключей доступа: endpoints + ошибки разбора.</summary>
public sealed record WorkerEndpointsParseResult(
    IReadOnlyList<WorkerEndpoint> Endpoints,
    IReadOnlyList<KeyParseError> Errors);

/// <summary>
/// KV префикса /etcd/api/ → живые endpoints API агентов. Формат value:
/// {"url","instance","since_unix","cert_thumbprint"?}. Битый JSON/без url —
/// KeyParseError, тик не роняет.
/// </summary>
public static class WorkerEndpointsParser
{
    public static WorkerEndpointsParseResult Parse(IReadOnlyList<Kv> kvs)
    {
        var endpoints = new List<WorkerEndpoint>();
        var errors = new List<KeyParseError>();
        foreach (var kv in kvs)
        {
            var instanceId = kv.Key[(kv.Key.LastIndexOf('/') + 1)..];
            if (instanceId.Length == 0)
            {
                errors.Add(new(kv.Key, "empty instance id in key"));
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(kv.Value);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("url", out var url)
                    || url.ValueKind != JsonValueKind.String)
                {
                    errors.Add(new(kv.Key, "missing url field"));
                    continue;
                }

                var rawUrl = url.GetString()!;
                if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsedUrl)
                    || parsedUrl.Scheme != Uri.UriSchemeHttps
                    || string.IsNullOrEmpty(parsedUrl.Host))
                {
                    errors.Add(new(kv.Key, $"invalid API url: {rawUrl}"));
                    continue;
                }

                endpoints.Add(new WorkerEndpoint(
                    instanceId,
                    rawUrl,
                    root.TryGetProperty("since_unix", out var unix)
                        && unix.ValueKind == JsonValueKind.Number
                        ? unix.GetInt64()
                        : 0,
                    root.TryGetProperty("cert_thumbprint", out var tp)
                        && tp.ValueKind == JsonValueKind.String
                        ? tp.GetString()
                        : null));
            }
            catch (JsonException e)
            {
                errors.Add(new(kv.Key, $"broken JSON: {e.Message}"));
            }
        }

        return new(endpoints, errors);
    }
}
