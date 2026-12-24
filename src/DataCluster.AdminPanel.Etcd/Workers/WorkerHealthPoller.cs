using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// Фоновый опрос /healthz агентов EtcdNode по последнему списку discovery
/// (AdminPanel:Workers:HealthIntervalSec; 15 c): 200 → Healthy, 503 → Degraded,
/// сеть/таймаут → Unreachable. /healthz — за mTLS.
/// </summary>
public sealed class WorkerHealthPoller(
    IDiscoveryStore discovery,
    IEtcdNodeHealthStore healthStore,
    IHttpClientFactory factory,
    IOptions<WorkerApiOptions> options,
    TimeProvider time,
    ILogger<WorkerHealthPoller> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var value = options.Value;
        if (!value.HealthEnabled)
        {
            logger.LogInformation("AdminPanel:Workers:HealthEnabled=false — /healthz polling is not started");
            return;
        }

        var seconds = value.HealthIntervalSec > 0 ? value.HealthIntervalSec : 15;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Ядро одного тика — публично для unit/integration-тестов.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        var endpoints = discovery.Current
            .Where(e => TryUri(e.Url, out _))
            .ToArray();
        var at = time.GetUtcNow();
        var results = await Task.WhenAll(endpoints.Select(e => ProbeAsync(e, at, ct)));
        healthStore.Replace([.. results.OrderBy(r => r.InstanceId, StringComparer.Ordinal)]);
    }

    private async Task<WorkerHealth> ProbeAsync(WorkerEndpoint endpoint, DateTimeOffset at, CancellationToken ct)
    {
        using var client = factory.CreateClient(WorkerApiGateway.HttpClientName);
        var timeout = options.Value.TimeoutSec;
        if (timeout > 0)
            client.Timeout = TimeSpan.FromSeconds(timeout);
        if (!TryUri(endpoint.Url, out var baseUri))
            return new WorkerHealth(endpoint.InstanceId, endpoint.Url, WorkerHealthStatus.Unreachable, at, "invalid API url");
        try
        {
            using var response = await client.GetAsync(new Uri(baseUri!, "/healthz"), ct);
            var status = response.IsSuccessStatusCode
                ? WorkerHealthStatus.Healthy
                : WorkerHealthStatus.Degraded;
            return new WorkerHealth(endpoint.InstanceId, endpoint.Url, status, at,
                status == WorkerHealthStatus.Healthy ? null : $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return new WorkerHealth(endpoint.InstanceId, endpoint.Url, WorkerHealthStatus.Unreachable, at, e.Message);
        }
    }

    private static bool TryUri(string value, out Uri? uri)
        => Uri.TryCreate(value, UriKind.Absolute, out uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrEmpty(uri.Host);
}
