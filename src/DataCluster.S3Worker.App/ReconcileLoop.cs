using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;
using Microsoft.Extensions.Logging;

namespace DataCluster.S3Worker.App;

// Набор веток тика реконсиляции (инъекция для юнит-проверки классификации).
public sealed record ReconcileLoopActions(
    Func<string, CancellationToken, ValueTask<Result>> Provision,
    Func<string, CancellationToken, ValueTask<Result>> Deprovision,
    Func<string, ClusterDomainState?, CancellationToken, ValueTask<Result>> Supervise);

// Тик 5 с (WorkerLoopsHostedService.TickInterval): опросный кэш домена без watch,
// классификация по config.state (arch/s3worker/08-operability.md §1), владение
// клэймом <C> на всём протяжении мутации, journal-before-manipulations,
// честные секции /healthz и счётчики /metrics (§4).
public sealed class ReconcileLoop(
    SettingsRepository repository,
    ClusterClaims claims,
    string workerInstance,
    TimeProvider clock,
    ILogger<ReconcileLoop> logger,
    ReconcileLoopActions actions,
    WorkerMetrics? metrics = null,
    HealthState? health = null,
    DockerNodeGateway? gateway = null)
{
    public static ReconcileLoop Create(
        SettingsRepository repository,
        ClusterClaims claims,
        DockerNodeGateway gateway,
        ProvisioningProcess provisioning,
        DeprovisioningProcess deprovisioning,
        NodeSupervisor supervisor,
        string workerInstance,
        TimeProvider clock,
        ILogger<ReconcileLoop> logger,
        WorkerMetrics? metrics = null,
        HealthState? health = null)
    {
        var wired = new ReconcileLoopActions(
            provisioning.RunAsync,
            deprovisioning.RunAsync,
            (cluster, domain, ct) =>
            {
                var result = supervisor.RunAsync(cluster, domain, ct);
                return DrainPhasesAsync(result, supervisor, metrics);
            });
        return new ReconcileLoop(repository, claims, workerInstance, clock, logger,
            wired, metrics, health, gateway);
    }

    public async ValueTask<Result> TickAsync(CancellationToken ct)
    {
        // Опросный кэш: один запрос /api/s3worker/settings/read на весь тик,
        // без watch и без дополнительных чтений домена внутри классификации.
        var domains = await repository.ReadDomainAsync(ct);
        if (!domains.IsSuccess)
        {
            metrics?.ReconcileTick(false);
            health?.MarkFailure(domains.Error!.Message);
            logger.LogWarning("S3Worker reconcile poll failed: {Error}", domains.Error!.Message);
            return domains.Error!;
        }

        await PingDockerHostsAsync(ct);
        var claimsActive = 0;
        var claimsLost = 0;

        foreach (var (cluster, state) in domains.Value)
        {
            if (ct.IsCancellationRequested)
                break;

            if (state.Config is null || state.ConfigError is not null)
            {
                metrics?.ReconcileBranch("skip");
                logger.LogWarning("S3Worker cluster {Cluster} skipped: config is missing or invalid", cluster);
                continue;
            }

            switch (state.Config.State)
            {
                case ClusterConfig.StateNotInitialized:
                    metrics?.ReconcileBranch("provision");
                    await RunBranchAsync(cluster, "provision", () => actions.Provision(cluster, ct), ct);
                    break;

                case ClusterConfig.StateToRemove:
                    metrics?.ReconcileBranch("deprovision");
                    await RunBranchAsync(cluster, "deprovision", () => actions.Deprovision(cluster, ct), ct);
                    break;

                default:
                    metrics?.ReconcileBranch("supervise");
                    var acquired = await claims.AcquireAsync(cluster, workerInstance,
                        clock.GetUtcNow().ToUnixTimeSeconds(), ct);
                    if (!acquired.IsSuccess)
                    {
                        metrics?.ReconcileClaim("error");
                        logger.LogWarning("S3Worker claim for {Cluster} is unavailable", cluster);
                        continue;
                    }
                    if (acquired.Value is not (LeaderDecision.Acquired or LeaderDecision.Renewed))
                    {
                        claimsLost++;
                        metrics?.ReconcileClaim("lost");
                        continue;
                    }
                    metrics?.ReconcileClaim(
                        acquired.Value == LeaderDecision.Acquired ? "acquired" : "renewed");
                    try
                    {
                        // Cancellation-гвард: живая сверка владения перед началом мутаций;
                        // отказ канала 3 или потеря клэйма прерывают тик.
                        var owned = await claims.VerifyAsync(cluster, workerInstance,
                            clock.GetUtcNow().ToUnixTimeSeconds(), ct);
                        if (!owned.IsSuccess || !owned.Value)
                        {
                            claimsLost++;
                            metrics?.ReconcileClaim(owned.IsSuccess ? "lost" : "error");
                            logger.LogWarning("S3Worker claim for {Cluster} is not verified", cluster);
                            continue;
                        }
                        claimsActive++;
                        await RunBranchAsync(cluster, "supervise",
                            () => actions.Supervise(cluster, state, ct), ct);
                    }
                    finally
                    {
                        await claims.ReleaseAsync(cluster, workerInstance, CancellationToken.None);
                    }
                    break;
            }
        }

        health?.MarkClaims(claimsActive, claimsLost);
        metrics?.ReconcileTick(true);
        return Result.Success();
    }

    private async ValueTask RunBranchAsync(
        string cluster, string branch, Func<ValueTask<Result>> run, CancellationToken ct)
    {
        try
        {
            var result = await run();
            if (!result.IsSuccess)
            {
                metrics?.ReconcileError();
                logger.LogWarning("S3Worker {Cluster} {Branch} failed: {Error}",
                    cluster, branch, result.Error!.Message);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            metrics?.ReconcileError();
            logger.LogWarning(e, "S3Worker {Cluster} {Branch} threw", cluster, branch);
        }
    }

    private async ValueTask PingDockerHostsAsync(CancellationToken ct)
    {
        if (gateway is null)
        {
            health?.MarkDockerHosts(new Dictionary<string, string>(StringComparer.Ordinal));
            return;
        }
        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var host in gateway.EffectiveOptions().Hosts)
        {
            var engine = gateway.EngineFor(host.Name);
            if (!engine.IsSuccess)
            {
                statuses[host.Name] = "Degraded";
                continue;
            }
            try
            {
                var ping = await engine.Value.PingAsync(ct);
                statuses[host.Name] = ping.IsSuccess ? "OK" : "Degraded";
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                statuses[host.Name] = "Degraded";
            }
        }
        health?.MarkDockerHosts(statuses);
    }

    private static async ValueTask<Result> DrainPhasesAsync(
        ValueTask<Result> run, NodeSupervisor supervisor, WorkerMetrics? metrics)
    {
        var result = await run;
        if (metrics is not null)
            metrics.ReconcilePhases(supervisor.DrainPhaseCounts());
        return result;
    }
}
