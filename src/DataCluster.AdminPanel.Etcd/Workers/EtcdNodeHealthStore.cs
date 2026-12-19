using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// Стор результатов опроса /healthz агентов EtcdNode: poller пишет,
/// SnapshotRefresher вносит готовым в снапшот (KV-тик не блокируется).
/// </summary>
public sealed class EtcdNodeHealthStore : IEtcdNodeHealthStore
{
    private volatile IReadOnlyList<WorkerHealth>? _current;

    public IReadOnlyList<WorkerHealth>? Current => _current;

    public void Replace(IReadOnlyList<WorkerHealth> health) => _current = health;
}

public interface IEtcdNodeHealthStore
{
    IReadOnlyList<WorkerHealth>? Current { get; }

    void Replace(IReadOnlyList<WorkerHealth> health);
}
