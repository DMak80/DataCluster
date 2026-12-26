namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Бюджет «не более одного структурного действия на каждый тип за тик»
/// (arch/etcdnode/processes/i-worker-reconcile.md §3).</summary>
public sealed class WorkerReconcileBudget
{
    private readonly HashSet<string> _consumed = new(StringComparer.Ordinal);

    public void Reset()
    {
        lock (_consumed)
            _consumed.Clear();
    }

    public bool TryConsume(string type)
    {
        lock (_consumed)
            return _consumed.Add(type);
    }

    public bool IsConsumed(string type)
    {
        lock (_consumed)
            return _consumed.Contains(type);
    }
}
