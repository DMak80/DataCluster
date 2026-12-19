using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>Хранилище текущего снапшота: читатели никогда не блокируются.</summary>
public interface ISnapshotStore
{
    /// <summary>До первого тика снапшота нет — потребители показывают «загрузка».</summary>
    EtcdSnapshot? Current { get; }

    /// <summary>Атомарная замена ссылки; писатель один — SnapshotRefresher.</summary>
    void Replace(EtcdSnapshot snapshot);
}

/// <summary>Volatile-реализация: писатель один, читатели не блокируются.</summary>
public sealed class SnapshotStore : ISnapshotStore
{
    private volatile EtcdSnapshot? _current;

    public EtcdSnapshot? Current => _current;

    public void Replace(EtcdSnapshot snapshot) => _current = snapshot;
}
