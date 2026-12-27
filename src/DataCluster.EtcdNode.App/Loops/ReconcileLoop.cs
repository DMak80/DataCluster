using System.Diagnostics;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core.HealthChecks;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Loops;

// Цикл доводки состава (arch/etcdnode/05-membership.md): лидер ClaimStore →
// кворум-гейт (StatusAsync → LeaderMemberId; без лидера — наблюдательный сон)
// → надзор (факты проблем) → MembershipProcess (недобор/перебор/замена)
// → orphan-cleanup; короткий сон ScanIntervalSec (пульсирующий).
// Не лидер — только попытка захвата и сон.
internal sealed class ReconcileLoop(
    EtcdNodeOptionsProvider options,
    ClaimStore claims,
    IEtcdGateway etcd,
    MembershipProcess membership,
    NodeSupervisor supervisor,
    IEtcdNodePasswordDelivery passwordDelivery,
    SeedLifecycleProcess seed,
    ApiTlsProcess apiTls,
    ManagedServiceProcess services,
    WorkerCoordinationProcess coordination,
    WorkerReconcileBudget budget,
    WorkerReconcileProcess workers,
    NodeCertRotationProcess rotation,
    DataCluster.Shared.Core.Hosting.ILoopProgress progress,
    ILoggerFactory loggerFactory,
    ILogger<ReconcileLoop> logger,
    HealthState health,
    EtcdAuthGate authGate,
    EtcdLeaderGate leaderGate,
    DataCluster.Shared.Metrics.Worker.WorkerMetricsInstrumentation metrics) : BackgroundService, IHealthCheckService
{
    public bool Inited { get; private set; }

    public bool Working { get; private set; }

    public Result StatusError { get; private set; } = Result.Success();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Гейт auth (задача 6, g §1): цикл не стартует, пока EtcdAuthProcess не
        // подтвердил креды (member add / вывод узлов — только после auth).
        try
        {
            await authGate.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return; // остановка хоста во время бутстрапа — цикл не стартовал
        }

        Inited = true;
        try
        {
            Working = true;
            while (!stoppingToken.IsCancellationRequested)
            {
                // Автомат вывода seed-узла (arch/etcdnode/processes/d-seed-lifecycle.md §3):
                // независим от лидер-клейма агента, тикает на каждом ScanInterval.
                if (options.Current.Role == EtcdNodeRole.Seed)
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

                // Гейт лидерства (08-operability.md §1): etcdNode-лидер только на
                // ноде, где локальный etcd — лидер etcd-кластера; не подтверждено —
                // клейм не берётся, а удерживаемый освобождается.
                var leadership = await leaderGate.ReconcileLeadershipAsync(stoppingToken);
                if (!leadership.IsSuccess && leadership.Error is { } gateError)
                    logger.LogWarning(gateError, "leadership gate failed: {Message}", gateError.Message);
                var isLeader = leadership.IsSuccess && leadership.Value;

                var started = Stopwatch.GetTimestamp();
                var tickResult = Result.Success();
                if (isLeader)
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
                var snapshot = options.Current;
                await DataCluster.Shared.Core.Hosting.PulsingDelay.SleepAsync(
                    TimeSpan.FromSeconds(snapshot.Loops.ScanIntervalSec),
                    TimeSpan.FromSeconds(snapshot.Loops.Watchdog.CheckIntervalSec),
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

        // Кворум-гейт: без лидера etcd ничего не трогаем (наблюдательный сон).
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
            return Result.Success(); // кластер без лидера — следующий тик

        var tick = new LeaderTick(
            new LeaderTickPhases(
                FactsPhase,
                (facts, token) => membership.TickAsync(facts.Dead, token),
                SupervisorPhase,
                (facts, token) => passwordDelivery.TickAsync(facts.Members, token),
                async token =>
                {
                    var tls = await apiTls.TickAsync(token);
                    return tls.IsSuccess ? Result.Success() : Result.Failed(tls.Error!);
                },
                services.TickAsync,
                workers.TickAsync,
                coordination.TickAsync,
                rotation.TickAsync),
            loggerFactory.CreateLogger<LeaderTick>(),
            budget: budget,
            structuralOpProbe: () => membership.LastStructuralOp is not null ? "etcdnode" : null);

        return await tick.RunAsync(ct);

        async Task<Result<LeaderFacts>> FactsPhase(CancellationToken token)
        {
            var members = await MemberListFailoverAsync(endpoints, token);
            if (!members.IsSuccess)
                return Result<LeaderFacts>.Failed(members.Error!);
            var (nodes, used) = await ReadNodesAsync(endpoints, token);
            var (managed, _) = EtcdContourMembers.Build(
                members.Value, used, options.Current.InstallationId);
            var facts = await supervisor.ObserveAsync(managed, nodes, token, progress);
            return facts.IsSuccess
                ? Result<LeaderFacts>.Success(new LeaderFacts(nodes, facts.Value, members.Value))
                : Result<LeaderFacts>.Failed(facts.Error!);
        }

        async Task<Result> SupervisorPhase(LeaderFacts facts, CancellationToken token)
        {
            return await supervisor.OrphanCleanupAsync(token);
        }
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

    private async Task<(IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes, IReadOnlyList<EtcdNodesParser.UsedName> Used)> ReadNodesAsync(
        string[] endpoints, CancellationToken ct)
    {
        foreach (var endpoint in endpoints)
        {
            var range = await etcd.RangeAsync(endpoint, EtcdDomainKeys.NodesPrefix, ct);
            if (range.IsSuccess)
                return (EtcdNodesParser.Parse(range.Value), EtcdNodesParser.ParseUsed(range.Value));
        }

        return ([], []);
    }
}
