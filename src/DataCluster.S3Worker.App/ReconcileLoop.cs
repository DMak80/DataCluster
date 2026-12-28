using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;
using Microsoft.Extensions.Logging;

namespace DataCluster.S3Worker.App;

// Набор веток тика реконсиляции (инъекция для юнит-проверки классификации).
// Трёхаргументный конструктор этапов 9–10 сохраняется: новые ветки необязательны.
public sealed record ReconcileLoopActions(
    Func<string, CancellationToken, ValueTask<Result>> Provision,
    Func<string, CancellationToken, ValueTask<Result>> Deprovision,
    Func<string, ClusterDomainState?, CancellationToken, ValueTask<Result>> Supervise,
    Func<string, CancellationToken, ValueTask<Result>>? Rotate = null,
    Func<string, CancellationToken, ValueTask<Result>>? AddNode = null,
    Func<string, CancellationToken, ValueTask<Result>>? RemoveNode = null,
    Func<string, CancellationToken, ValueTask<Result>>? MeshGovernance = null,
    Func<string, CancellationToken, ValueTask<Result>>? SyncProbe = null);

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
        HealthState? health = null,
        MeshGovernor? mesh = null,
        CredentialsRotator? rotate = null,
        AddNodeProcess? addNode = null,
        RemoveNodeProcess? removeNode = null,
        SyncProbeProcess? probe = null)
    {
        var wired = new ReconcileLoopActions(
            provisioning.RunAsync,
            deprovisioning.RunAsync,
            (cluster, domain, ct) =>
            {
                var result = supervisor.RunAsync(cluster, domain, ct);
                return DrainPhasesAsync(result, supervisor, metrics);
            },
            rotate is null ? null : rotate.RunAsync,
            addNode is null ? null : addNode.RunAsync,
            removeNode is null ? null : removeNode.RunAsync,
            mesh is null ? null : ((cluster, ct) => DrainMeshAsync(mesh.ConvergeActiveAsync(cluster, ct), mesh, metrics)),
            probe is null ? null : ((cluster, ct) => DrainProbeAsync(probe.RunAsync(cluster, ct), probe, metrics)));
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
                        await RunActiveBranchAsync(cluster, state, ct);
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

    private async ValueTask RunActiveBranchAsync(
        string cluster, ClusterDomainState state, CancellationToken ct)
    {
        metrics?.ReconcileBranch("supervise");
        var rotationKey = $"/s3worker/rotations/{cluster}";
        // Живая заявка ротации — эксклюзивная ветка H (arch/s3worker/08-operability.md §1).
        if (state.RotationRequest is not null || state.Items.ContainsKey(rotationKey))
        {
            metrics?.ReconcilePhase("rotate");
            await RunBranchAsync(cluster, "rotate",
                () => RunOptionalAsync(actions.Rotate, cluster, ct), ct);
            return;
        }

        // Без заявки: C → D → E → G → F; ошибка G прерывает ветку до зонда.
        await RunBranchAsync(cluster, "supervise",
            () => actions.Supervise(cluster, state, ct), ct);
        await RunBranchAsync(cluster, "add-node",
            () => RunOptionalAsync(actions.AddNode, cluster, ct), ct);
        await RunBranchAsync(cluster, "remove-node",
            () => RunOptionalAsync(actions.RemoveNode, cluster, ct), ct);
        var mesh = await RunBranchAsync(cluster, "mesh-governance",
            () => RunOptionalAsync(actions.MeshGovernance, cluster, ct), ct);
        if (mesh.IsSuccess)
        {
            await RunBranchAsync(cluster, "sync-probe",
                () => RunOptionalAsync(actions.SyncProbe, cluster, ct), ct);
        }
    }

    private static ValueTask<Result> RunOptionalAsync(
        Func<string, CancellationToken, ValueTask<Result>>? action, string cluster, CancellationToken ct)
        => action is null ? ValueTask.FromResult(Result.Success()) : action(cluster, ct);

    private async ValueTask<Result> RunBranchAsync(
        string cluster, string branch, Func<ValueTask<Result>> run, CancellationToken ct)
    {
        try
        {
            var result = await run();
            if (result.IsSuccess)
                return Result.Success();
            metrics?.ReconcileError();
            logger.LogWarning("S3Worker {Cluster} {Branch} failed: {Error}",
                cluster, branch, result.Error!.Message);
            return result.Error!;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            metrics?.ReconcileError();
            logger.LogWarning(e, "S3Worker {Cluster} {Branch} threw", cluster, branch);
            return Result.Failed(e);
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

    private static async ValueTask<Result> DrainMeshAsync(
        ValueTask<Result> run, MeshGovernor mesh, WorkerMetrics? metrics)
    {
        var result = await run;
        if (metrics is not null)
            metrics.MeshOperations(mesh.DrainCounts());
        return result;
    }

    private static async ValueTask<Result> DrainProbeAsync(
        ValueTask<Result> run, SyncProbeProcess probe, WorkerMetrics? metrics)
    {
        var result = await run;
        if (metrics is not null)
            metrics.SyncProbeOperations(probe.DrainCounts());
        return result;
    }
}
