using DataCluster.S3Worker.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.S3Worker.App;

// Фоновый цикл воркера (arch/s3worker/processes/j-worker-leader-election.md §1,
// arch/s3worker/08-operability.md §1): тик 5 с на TimeProvider, выбор лидерства
// через канал 3, координационная отметка heartbeat и запуск тика реконсиляции
// после координационного тика; отмена CancellationToken доходит до HTTP-вызовов.
// Лидерство воркеров не привязано к лидерству etcd.
public sealed class WorkerLoopsHostedService(
    S3WorkerOptions options,
    HttpClient channel3,
    HealthState health,
    WorkerMetrics metrics,
    TimeProvider clock,
    ILogger<WorkerLoopsHostedService> logger,
    ReconcileLoop? reconcile = null) : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);

    private LeaderDecision? _previousDecision;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        health.MarkMtlsReady();
        using var timer = new PeriodicTimer(TickInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await TickAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Штатный останов hosted-сервиса.
        }
    }

    internal async Task TickAsync(CancellationToken ct)
    {
        var nowUnix = clock.GetUtcNow().ToUnixTimeSeconds();
        var discovered = await EtcdChannel3Client.DiscoverAsync(channel3, options.EtcdNodes, ct);
        if (!discovered.IsSuccess)
        {
            metrics.ApiOperation(false);
            health.MarkFailure(discovered.Error!.Message);
            return;
        }

        var decision = LeaderDecision.Unavailable;
        string? baseUrl = null;
        foreach (var node in discovered.Value)
        {
            var evaluated = await LeaderElection.EvaluateAsync(
                channel3, node.Url, options.Instance, nowUnix, ct);
            var ok = evaluated.IsSuccess && evaluated.Value != LeaderDecision.Unavailable;
            metrics.ApiOperation(ok);
            if (!ok)
                continue;

            decision = evaluated.Value;
            baseUrl = node.Url;
            break;
        }

        if (baseUrl is null)
        {
            health.MarkFailure("leader election unavailable");
            await SendHeartbeatAsync(discovered.Value[0].Url, false, nowUnix, ct);
            return;
        }

        var leaderClaim = decision is LeaderDecision.Acquired or LeaderDecision.Renewed;
        if (leaderClaim && _previousDecision is not (LeaderDecision.Acquired or LeaderDecision.Renewed))
        {
            metrics.LeaderTransition();
            logger.LogInformation("S3Worker {Instance} acquired leadership", options.Instance);
        }

        _previousDecision = decision;
        var heartbeatOk = await SendHeartbeatAsync(baseUrl, leaderClaim, nowUnix, ct);
        health.MarkTick(decision, heartbeatOk);
        if (reconcile is not null)
            await reconcile.TickAsync(ct);
    }

    private async Task<bool> SendHeartbeatAsync(
        string baseUrl, bool leaderClaim, long nowUnix, CancellationToken ct)
    {
        var built = HeartbeatLoop.Build(options.Instance, options.AdvertiseUrl, leaderClaim, clock);
        if (!built.IsSuccess)
            return false;

        var sent = await HeartbeatLoop.SendAsync(channel3, baseUrl, built.Value, ct);
        metrics.ApiOperation(sent.IsSuccess);
        return sent.IsSuccess;
    }
}
