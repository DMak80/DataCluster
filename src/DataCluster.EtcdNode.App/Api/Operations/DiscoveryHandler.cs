using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api.Operations;

/// <summary>GET /api/discovery/nodes (07-api.md §3, 09 §1):
/// агрегирует lease-ключи /etcd/api/&lt;id&gt; локального etcd агента через
/// аутентифицированный gateway; 200-массив валидных значений ключей в
/// порядке ключей, 503 — отказ чтения (маппинг в ApiModule); кэша нет,
/// чтение на каждый запрос.</summary>
public sealed class DiscoveryHandler(IEtcdGateway gateway)
{
    public async Task<Result<IReadOnlyList<JsonElement>>> HandleAsync(CancellationToken ct)
    {
        var range = await gateway.RangeAsync(
            EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.ApiPrefix, ct);
        if (!range.IsSuccess)
            return Result<IReadOnlyList<JsonElement>>.Failed(range.Error!);

        var items = new List<JsonElement>();
        foreach (var kv in range.Value.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            // Ключ /etcd/api/ без <id> — не запись узла.
            if (kv.Key.Length <= EtcdDomainKeys.ApiPrefix.Length)
                continue;

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(kv.Value);
            }
            catch (JsonException)
            {
                continue; // битое значение не роняет discovery
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    continue;
                if (!root.TryGetProperty("url", out var url)
                    || url.ValueKind != JsonValueKind.String
                    || url.GetString() is not { } rawUrl
                    || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsed)
                    || parsed.Scheme != Uri.UriSchemeHttps
                    || string.IsNullOrEmpty(parsed.Host))
                    continue;
                items.Add(root.Clone()); // Clone — JsonElement переживает dispose документа
            }
        }

        return Result<IReadOnlyList<JsonElement>>.Success(items);
    }
}
