namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Решение имплементера при сравнении желаемого числа с docker-фактом
/// (arch/etcdnode/11-workers.md §2, processes/i-worker-reconcile.md §2).</summary>
public sealed record WorkerReconcileDecision(int Desired, int Actual, string State);
