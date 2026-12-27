using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Workers;

/// <summary>Имплементер воркера типа <c>etcdnode</c> (arch/etcdnode/11-workers.md §2/§3/§4,
/// processes/i-worker-reconcile.md §2/§3): желаемое число из /etcd/config, фактическое —
/// по docker-факту атрибутированных контейнеров (канонические метки либо legacy
/// etcdnode=member, каждый контейнер считается один раз); добавление/удаление —
/// ровно одна структурная операция за тик через MembershipProcess под общим
/// WorkerReconcileBudget; удаление отметки только удалённого экземпляра.</summary>
public sealed class EtcdNodeWorkerImplementer : WorkerImplementerBase
{
    private readonly IEtcdGateway _gateway;
    private readonly string[] _endpoints;
    private readonly IManagedServiceDocker _docker;
    private readonly MembershipProcess _membership;
    private readonly WorkerReconcileBudget _budget;
    private readonly WorkerCoordinationStore _store;
    private readonly ILogger<EtcdNodeWorkerImplementer> _logger;

    public EtcdNodeWorkerImplementer(
        IEtcdGateway gateway, string[] endpoints, IManagedServiceDocker docker,
        MembershipProcess membership, WorkerReconcileBudget budget,
        WorkerCoordinationStore store, Func<(int ActiveSec, int UnreachableSec)> liveness,
        TimeProvider time, ILogger<EtcdNodeWorkerImplementer> logger)
        : base(store, endpoints[0], liveness, time)
    {
        _gateway = gateway;
        _endpoints = endpoints;
        _docker = docker;
        _membership = membership;
        _budget = budget;
        _store = store;
        _logger = logger;
    }

    public override string Type => "etcdnode";

    public override async Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct)
    {
        var desired = 0;
        var knownDesired = false;
        Result<Kv?> last = default;
        foreach (var endpoint in _endpoints)
        {
            var got = await _gateway.GetAsync(endpoint, EtcdDomainKeys.ConfigKey, ct);
            if (got.IsSuccess)
            {
                last = got;
                if (EtcdConfigJson.Parse(got.Value?.Value ?? string.Empty) is { } parsed)
                {
                    knownDesired = true;
                    desired = parsed.Nodes;
                }
                break;
            }
            last = got;
        }

        var listed = await _docker.ListContainersAsync("", all: true, ct);
        if (!listed.IsSuccess)
            return Result<WorkerReconcileDecision>.Failed(listed.Error!);
        var actual = listed.Value.Count(c =>
            WorkerAttribution.IsAttributed(c.Labels, Type)
            || WorkerAttribution.IsLegacyEtcdNode(c.Labels));

        if (!knownDesired)
        {
            if (!last.IsSuccess)
                _logger.LogWarning("worker reconcile desired config unavailable: type={Type}", Type);
            return Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(0, actual, WorkerReconcileState.DesiredUnknown));
        }

        var state = actual < desired
            ? WorkerReconcileState.StartOne
            : actual > desired
                ? WorkerReconcileState.StopOne
                : WorkerReconcileState.InSync;
        return Result<WorkerReconcileDecision>.Success(new WorkerReconcileDecision(desired, actual, state));
    }

    public override async Task<Result> StartOneAsync(CancellationToken ct)
    {
        // Приоритет (1): начатая замена не прерывается, вторая структурная операция
        // etcdnode не начинается (arch/etcdnode/08-operability.md §1).
        var active = await _membership.HasActiveReplacementAsync(ct);
        if (!active.IsSuccess)
            return Result.Failed(active.Error!);
        if (active.Value)
            return Result.Success();

        // Единственное списание бюджета на тип за тик: процесс I только проверяет
        // IsConsumed, не вызывая TryConsume повторно.
        if (!_budget.TryConsume(Type))
            return Result.Success();
        var added = await _membership.AddOneAsync(ct);
        return added;
    }

    public override async Task<Result> StopOneAsync(CancellationToken ct)
    {
        var active = await _membership.HasActiveReplacementAsync(ct);
        if (!active.IsSuccess)
            return Result.Failed(active.Error!);
        if (active.Value)
            return Result.Success();

        if (!_budget.TryConsume(Type))
            return Result.Success();
        var removed = await _membership.RemoveOneAsync(ct);
        if (!removed.IsSuccess)
            return Result.Failed(removed.Error!);
        if (removed.Value is { Length: > 0 } instance)
        {
            var deleted = await _store.DeleteHeartbeatAsync(Type, instance, _endpoints[0], ct);
            if (!deleted.IsSuccess)
            {
                return Result.Failed(deleted.Error!);
            }
        }
        return Result.Success();
    }
}
