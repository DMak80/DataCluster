using System.Net;
using System.Net.Http;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Discovery;

/// <summary>
/// Опрос discovery раз в 5 с (arch/adminpanel/02-etcd-contract.md §5): кандидаты —
/// URL последнего списка, затем входные точки env; 200 с JSON-массивом заменяет
/// список целиком (включая []); при отказе всех — последний список сохраняется.
/// </summary>
public sealed class DiscoveryPoller(
    IOptions<ApiOptions> apiOptions,
    IOptions<WorkerApiOptions> workerOptions,
    IHttpClientFactory factory,
    IDiscoveryStore store,
    ILogger<DiscoveryPoller> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private bool _failing;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            await PollOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Ядро одного тика — публично для unit/integration-тестов.</summary>
    public async Task<Result> PollOnceAsync(CancellationToken ct)
    {
        var entryPoints = ValidUrls(apiOptions.Value.Endpoints);
        var known = ValidUrls([.. store.Current.Select(e => e.Url)]);
        var candidates = known.Concat(entryPoints)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (candidates.Length == 0)
        {
            WarnFailure("AdminPanel:Api:Endpoints is not set or invalid");
            return Result.Failed(new InvalidOperationException("AdminPanel:Api:Endpoints is not set or invalid"));
        }

        using var client = factory.CreateClient(WorkerApiGateway.HttpClientName);
        var seconds = workerOptions.Value.TimeoutSec;
        if (seconds > 0)
            client.Timeout = TimeSpan.FromSeconds(seconds);

        var lastError = "no candidates";
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var uri = new Uri(new Uri(candidate), "/api/discovery/nodes");
                using var response = await client.GetAsync(uri, ct);
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    lastError = $"HTTP {(int)response.StatusCode}";
                    continue;
                }
                var parsed = DiscoveryResponseParser.Parse(
                    await response.Content.ReadAsStringAsync(ct));
                if (parsed is null)
                {
                    lastError = "discovery response is not a JSON array";
                    continue;
                }

                store.Replace(parsed.Endpoints);
                if (_failing)
                {
                    _failing = false;
                    logger.LogInformation("discovery poll recovered ({Count} endpoints)", parsed.Endpoints.Count);
                }
                return Result.Success();
            }
            catch (HttpRequestException)
            {
                lastError = "transport error";
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                lastError = "request timeout";
            }
        }

        WarnFailure(lastError);
        return Result.Failed(new InvalidOperationException("discovery poll failed: " + lastError));
    }

    private void WarnFailure(string reason)
    {
        if (_failing)
            return;
        _failing = true;
        logger.LogWarning(
            "discovery poll failed — last known list kept ({Count} endpoints): {Reason}",
            store.Current.Count, reason);
    }

    private static string[] ValidUrls(IEnumerable<string> values)
        => [.. values.Where(static raw =>
            Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrEmpty(uri.Host))];
}
