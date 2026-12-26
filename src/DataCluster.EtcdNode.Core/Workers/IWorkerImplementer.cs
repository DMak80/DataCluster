namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Общий интерфейс имплементера запуска/останова воркеров: пять обязательных
/// элементов контракта (arch/etcdnode/11-workers.md §2).</summary>
public interface IWorkerImplementer
{
    string Type { get; }

    Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct);

    Task<Result> StartOneAsync(CancellationToken ct);

    Task<Result> StopOneAsync(CancellationToken ct);

    Task<Result<IReadOnlyList<WorkerAddressStatusItem>>> GetAddressAndStatusAsync(CancellationToken ct);
}
