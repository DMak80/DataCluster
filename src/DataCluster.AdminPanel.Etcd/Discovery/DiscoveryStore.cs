using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Discovery;

/// <summary>Последний полученный список discovery; замена атомарная, читатели не блокируются.</summary>
public interface IDiscoveryStore
{
    /// <summary>До первого успеха/после успешного [] — пустой список (не null).</summary>
    IReadOnlyList<WorkerEndpoint> Current { get; }

    /// <summary>Атомарная замена ссылки; писатель один — DiscoveryPoller.</summary>
    void Replace(IReadOnlyList<WorkerEndpoint> endpoints);
}

/// <summary>Volatile-реализация: читатели не блокируются, Current никогда не null.</summary>
public sealed class DiscoveryStore : IDiscoveryStore
{
    private volatile IReadOnlyList<WorkerEndpoint> _current = [];

    public IReadOnlyList<WorkerEndpoint> Current => _current;

    public void Replace(IReadOnlyList<WorkerEndpoint> endpoints) => _current = endpoints;
}
