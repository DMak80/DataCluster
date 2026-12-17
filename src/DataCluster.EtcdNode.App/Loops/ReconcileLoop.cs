using System.Diagnostics;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.Shared.Core.HealthChecks;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Loops;

// Цикл доводки состава (arch/etcdnode/05-membership.md): лидер ClaimStore →
// кворум-гейт (StatusAsync → LeaderMemberId; без лидера — наблюдательный сон)
// → надзор (факты проблем) → MembershipProcess (недобор/перебор/замена)
// → repair → orphan-cleanup; короткий сон ScanIntervalSec (пульсирующий).
// Не лидер — только попытка захвата и сон.
internal sealed class ReconcileLoop(
    EtcdNodeOptions options,
    ClaimStore claims,
    IEtcdGateway etcd,
    MembershipProcess membership,
    NodeSupervisor supervisor,
    SeedLifecycleProcess seed,
    EtcdPortAllocStore portAlloc,
    DataCluster.Shared.Core.Hosting.ILoopProgress progress,
    ILogger<ReconcileLoop> logger,
    HealthState health,
    DataCluster.Shared.Metrics.Worker.WorkerMetricsInstrumentation metrics) : BackgroundService, IHealthCheckService
{
    public bool Inited { get; private set; }

    public bool Working { get; private set; }

    public Result StatusError { get; private set; } = Result.Success();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Inited = true;
        try
        {
            Working = true;
            while (!stoppingToken.IsCancellationRequested)
            {
                // Автомат вывода seed-узла (arch/etcdnode/processes/d-seed-lifecycle.md §3):
                // независим от лидер-клейма агента, тикает на каждом ScanInterval.
                if (options.Role == EtcdNodeRole.Seed)
                {
                    health.MarkReconcileActivity();
                    try
                    {
                        await seed.TickAsync(stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // Ошибка seed-тика не валит membership-тик и хост: лог, повтор следующим тиком.
                        logger.LogError(ex, "seed lifecycle tick failed: {Message}", ex.Message);
                    }
                    finally
                    {
                        health.MarkReconcileActivity();
                    }
                }

                if (!claims.IsLeader)
                {
                    var became = await claims.TryBecomeLeaderAsync(stoppingToken);
                    if (became.IsSuccess && became.Value)
                        logger.LogInformation("membership leadership acquired: {InstanceId}", claims.InstanceId);
                }

                var started = Stopwatch.GetTimestamp();
                var tickResult = Result.Success();
                if (claims.IsLeader)
                {
                    try
                    {
                        // Cancellation-гвард лидерства (документ pg вне скоупа): потеря leader-lease
                        // прерывает тик доводки состава; цикл продолжит как не-лидер.
                        using var leaderLease = CancellationTokenSource.CreateLinkedTokenSource(
                            stoppingToken, claims.LeaderToken);
                        var tick = await TickLeaderAsync(leaderLease.Token);
                        if (!tick.IsSuccess && tick.Error is { } error)
                        {
                            logger.LogWarning(error, "membership tick failed: {Message}", error.Message);
                            tickResult = tick;
                        }
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Потеря leader-lease прервала тик (гвард лидерства): не ошибка —
                        // цикл продолжит как не-лидер и пере-захватит ≤ TTL + тик скана.
                        logger.LogWarning("membership leadership lost mid-tick");
                    }
                }

                health.MarkReconcileActivity();
                health.MarkReconcileTick(ok: tickResult.IsSuccess, claimsHeld: 1);
                metrics.LoopTick("reconcile", ok: tickResult.IsSuccess);
                metrics.LoopDuration("reconcile", Stopwatch.GetElapsedTime(started).TotalSeconds);
                await DataCluster.Shared.Core.Hosting.PulsingDelay.SleepAsync(
                    TimeSpan.FromSeconds(options.Loops.ScanIntervalSec),
                    TimeSpan.FromSeconds(options.Loops.Watchdog.CheckIntervalSec),
                    health.MarkReconcileActivity, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // штатная остановка host'а
        }
        finally
        {
            Working = false;
        }
    }

    private async Task<Result> TickLeaderAsync(CancellationToken ct)
    {
        string[] endpoints = [EtcdDomainKeys.LocalEndpoint];

        // Кворум-гейт: без лидера состав не трогаем.
        EtcdStatusPayload? status = null;
        foreach (var endpoint in endpoints)
        {
            var probe = await etcd.StatusAsync(endpoint, ct);
            if (probe.IsSuccess)
            {
                status = probe.Value;
                break;
            }
        }

        if (status?.LeaderMemberId is null)
            return Result.Success(); // наблюдение: кластер без лидера — следующий тик

        var members = await MemberListFailoverAsync(endpoints, ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var (managed, _) = EtcdContourMembers.Build(members.Value);

        var nodes = await ReadNodesAsync(endpoints, ct);
        var portsResult = await portAlloc.ReadAllAsync(ct);
        var ports = portsResult.IsSuccess
            ? portsResult.Value
            : new Dictionary<int, EtcdPortAllocStore.NodePort>();

        // Надзор: факты проблем (метки ProblemSinceUnix) + state-актуализация.
        var facts = await supervisor.ObserveAsync(managed, nodes, ports, ct, progress);
        if (!facts.IsSuccess)
            return Result.Failed(facts.Error!);

        // Доводка состава (недобор/перебор/авто-замена).
        var converged = await membership.TickAsync(facts.Value, ct);
        if (!converged.IsSuccess)
            return converged;

        // Repair (один шаг) + orphan-cleanup (каждый своряет состав/объекты
        // сам — снимок начала тика не отражает изменений этого же тика).
        var repaired = await supervisor.RepairAsync(nodes, ports, ct);
        if (!repaired.IsSuccess)
            return Result.Failed(repaired.Error!);
        return await supervisor.OrphanCleanupAsync(ct);
    }

    private async Task<Result<IReadOnlyList<EtcdMember>>> MemberListFailoverAsync(
        string[] endpoints, CancellationToken ct)
    {
        Result<IReadOnlyList<EtcdMember>> last = default;
        foreach (var endpoint in endpoints)
        {
            var list = await etcd.MemberListAsync(endpoint, ct);
            if (list.IsSuccess)
                return list;
            last = list;
        }

        return Result<IReadOnlyList<EtcdMember>>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<IReadOnlyList<EtcdNodesParser.ManagedNodeState>> ReadNodesAsync(
        string[] endpoints, CancellationToken ct)
    {
        foreach (var endpoint in endpoints)
        {
            var range = await etcd.RangeAsync(endpoint, EtcdDomainKeys.NodesPrefix, ct);
            if (range.IsSuccess)
                return EtcdNodesParser.Parse(range.Value);
        }

        return [];
    }
}
