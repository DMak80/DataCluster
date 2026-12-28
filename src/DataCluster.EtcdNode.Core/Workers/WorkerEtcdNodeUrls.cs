using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Общий механизм определения текущих адресов EtcdNode для env
/// создаваемых воркеров (arch/etcdnode/11-workers.md §5): источник — lease-ключи
/// /etcd/api/&lt;id&gt; (GET /api/discovery/nodes), URL https://...; failover по
/// endpoint'ам своего контура, сортировка по ключу Ordinal, дедупликация, без
/// завязки на etcd-seed. Никаких секретов в результат не попадает.</summary>
public static class WorkerEtcdNodeUrls
{
    public static async Task<Result<IReadOnlyList<string>>> ReadAsync(
        IEtcdGateway gateway, string[] endpoints, CancellationToken ct)
    {
        Result<IReadOnlyList<Kv>> range = default;
        foreach (var endpoint in endpoints)
        {
            range = await gateway.RangeAsync(endpoint, EtcdDomainKeys.ApiPrefix, ct);
            if (range.IsSuccess)
                break;
        }

        if (!range.IsSuccess)
            return Result<IReadOnlyList<string>>.Failed(range.Error!);

        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in range.Value.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (kv.Key.Length <= EtcdDomainKeys.ApiPrefix.Length)
                continue;
            var url = TryParseUrl(kv.Value);
            if (url is not null && seen.Add(url))
                urls.Add(url);
        }

        return urls.Count > 0
            ? Result<IReadOnlyList<string>>.Success(urls)
            : Result<IReadOnlyList<string>>.Failed(
                new ApplicationException("no live EtcdNode API URLs in /etcd/api/"));
    }

    public static string Join(IEnumerable<string> urls) => string.Join(';', urls);

    private static string? TryParseUrl(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("url", out var url)
                || url.ValueKind != JsonValueKind.String
                || url.GetString() is not { } value
                || !Uri.TryCreate(value, UriKind.Absolute, out var parsed)
                || !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(parsed.Host))
                return null;
            return value;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
