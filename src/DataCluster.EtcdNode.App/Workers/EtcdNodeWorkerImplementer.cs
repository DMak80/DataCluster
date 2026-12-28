using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Workers;

/// <summary>Имплементер воркера типа <c>etcdnode</c> (arch/etcdnode/11-workers.md §2/§3/§4,
/// processes/i-worker-reconcile.md §2/§3): желаемое число из /etcd/config, фактическое —
/// по docker-факту атрибутированных контейнеров СВОЕГО контура (канонические
/// метки либо legacy etcdnode=member, сеть контура и &lt;i&gt; из EtcdNodeName;
/// каждый контейнер считается один раз); добавление/удаление — ровно одна
/// структурная операция за тик через MembershipProcess под общим
/// WorkerReconcileBudget (бюджет списывается только при реальной мутации);
/// удаление отметки только удалённого экземпляра.</summary>
public sealed class EtcdNodeWorkerImplementer : WorkerImplementerBase
{
    private readonly IEtcdGateway _gateway;
    private readonly string[] _endpoints;
    private readonly IManagedServiceDocker _docker;
    private readonly MembershipProcess _membership;
    private readonly WorkerReconcileBudget _budget;
    private readonly WorkerCoordinationStore _store;
    private readonly ILogger<EtcdNodeWorkerImplementer> _logger;
    private readonly Func<ushort?>? _installationId;
    private readonly Func<string>? _network;

    public EtcdNodeWorkerImplementer(
        IEtcdGateway gateway, string[] endpoints, IManagedServiceDocker docker,
        MembershipProcess membership, WorkerReconcileBudget budget,
        WorkerCoordinationStore store, Func<(int ActiveSec, int UnreachableSec)> liveness,
        TimeProvider time, ILogger<EtcdNodeWorkerImplementer> logger)
        : this(gateway, endpoints, docker, membership, budget, store, liveness, time, logger,
            installationId: null, network: null)
    {
    }

    public EtcdNodeWorkerImplementer(
        IEtcdGateway gateway, string[] endpoints, IManagedServiceDocker docker,
        MembershipProcess membership, WorkerReconcileBudget budget,
        WorkerCoordinationStore store, Func<(int ActiveSec, int UnreachableSec)> liveness,
        TimeProvider time, ILogger<EtcdNodeWorkerImplementer> logger,
        Func<ushort?>? installationId, Func<string>? network)
        : base(store, endpoints[0], liveness, time)
    {
        _gateway = gateway;
        _endpoints = endpoints;
        _docker = docker;
        _membership = membership;
        _budget = budget;
        _store = store;
        _logger = logger;
        _installationId = installationId;
        _network = network;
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
        var actual = 0;
        foreach (var container in listed.Value)
        {
            if (!WorkerAttribution.IsAttributed(container.Labels, Type)
                && !WorkerAttribution.IsLegacyEtcdNode(container.Labels))
                continue;
            if (await IsOwnContainerAsync(container, ct))
                actual++;
        }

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

        if (_budget.IsConsumed(Type))
            return Result.Success();
        var added = await _membership.AddOneAsync(ct);
        if (added.IsSuccess && _membership.LastStructuralOp is not null)
            _budget.TryConsume(Type);
        return added;
    }

    public override async Task<Result> StopOneAsync(CancellationToken ct)
    {
        var active = await _membership.HasActiveReplacementAsync(ct);
        if (!active.IsSuccess)
            return Result.Failed(active.Error!);
        if (active.Value)
            return Result.Success();

        if (_budget.IsConsumed(Type))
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
        if (_membership.LastStructuralOp is not null)
            _budget.TryConsume(Type);
        return Result.Success();
    }

    /// <summary>Фильтр docker-факта своего контура: контейнер в сети контура и
    /// с &lt;i&gt; своего installation ID в имени или метке instance
    /// (11-workers.md §3, i-worker-reconcile.md §2, A6).</summary>
    private async Task<bool> IsOwnContainerAsync(DockerContainer container, CancellationToken ct)
    {
        if (_installationId?.Invoke() is { } installationId)
        {
            var name = container.Names.FirstOrDefault()?.TrimStart('/') ?? container.Id;
            var instance = container.Labels is not null
                           && container.Labels.TryGetValue(WorkerAttribution.InstanceKey, out var labelInstance)
                ? labelInstance
                : name;
            if (!EtcdNodeName.TryParse(name, out var parts)
                && !EtcdNodeName.TryParse(instance, out parts))
                return false;
            if (parts.InstallationId != installationId)
                return false;
        }

        if (_network?.Invoke() is { Length: > 0 } network)
        {
            var inspect = await _docker.InspectContainerAsync(container.Id, ct);
            if (!inspect.IsSuccess
                || inspect.Value.Networks?.Contains(network, StringComparer.Ordinal) != true)
                return false;
        }

        return true;
    }
}
