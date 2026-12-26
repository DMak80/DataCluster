namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Общая реализация пятого элемента интерфейса имплементера: адреса и статусы
/// из координационных отметок без кэша (arch/etcdnode/11-workers.md §2,
/// 12-worker-coordination.md §2–§3).</summary>
public abstract class WorkerImplementerBase(
    WorkerCoordinationStore store, string endpoint,
    Func<(int ActiveSec, int UnreachableSec)> liveness, TimeProvider time) : IWorkerImplementer
{
    public abstract string Type { get; }

    public abstract Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct);

    public abstract Task<Result> StartOneAsync(CancellationToken ct);

    public abstract Task<Result> StopOneAsync(CancellationToken ct);

    public async Task<Result<IReadOnlyList<WorkerAddressStatusItem>>> GetAddressAndStatusAsync(CancellationToken ct)
    {
        var read = await store.ReadHeartbeatsAsync(Type, endpoint, ct);
        if (!read.IsSuccess)
            return Result<IReadOnlyList<WorkerAddressStatusItem>>.Failed(read.Error!);

        var (active, unreachable) = liveness();
        return Result<IReadOnlyList<WorkerAddressStatusItem>>.Success(
            WorkerCoordinationRules.BuildItems(read.Value, time.GetUtcNow().ToUnixTimeSeconds(), active, unreachable));
    }
}
