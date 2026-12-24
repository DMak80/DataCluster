using System.Text.Json;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Discovery;

public sealed record DiscoveryParseResult(IReadOnlyList<WorkerEndpoint> Endpoints, int Skipped);

/// <summary>
/// Толерантный разбор ответа GET /api/discovery/nodes
/// (arch/adminpanel/02-etcd-contract.md §5): JSON-массив объектов;
/// обязательны url (абсолютный https с хостом) и instance (непустая строка);
/// since_unix → 0, cert_thumbprint → null при отсутствии/неверном типе;
/// невалидные элементы пропускаются. null — тело не JSON-массив/битый JSON.
/// </summary>
public static class DiscoveryResponseParser
{
    public static DiscoveryParseResult? Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return null;
            var endpoints = new List<WorkerEndpoint>();
            var skipped = 0;
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("url", out var urlElement)
                    || urlElement.ValueKind != JsonValueKind.String
                    || urlElement.GetString() is not { } rawUrl
                    || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsedUrl)
                    || parsedUrl.Scheme != Uri.UriSchemeHttps
                    || string.IsNullOrEmpty(parsedUrl.Host)
                    || !element.TryGetProperty("instance", out var instanceElement)
                    || instanceElement.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(instanceElement.GetString()))
                {
                    skipped++;
                    continue;
                }

                var sinceUnix = element.TryGetProperty("since_unix", out var sinceElement)
                    && sinceElement.ValueKind == JsonValueKind.Number
                    && sinceElement.TryGetInt64(out var unix)
                    ? unix
                    : 0;
                var thumbprint = element.TryGetProperty("cert_thumbprint", out var thumbElement)
                    && thumbElement.ValueKind == JsonValueKind.String
                    ? thumbElement.GetString()
                    : null;
                endpoints.Add(new WorkerEndpoint(
                    instanceElement.GetString()!, rawUrl, sinceUnix, thumbprint));
            }

            return new DiscoveryParseResult(endpoints, skipped);
        }
    }
}
