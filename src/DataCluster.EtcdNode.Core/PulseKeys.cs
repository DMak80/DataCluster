namespace DataCluster.EtcdNode.Core;

/// <summary>Канонический список пульсирующих ключей etcd
/// (arch/etcdnode/02-snapshots.md §3.1): временные метки живости сервисов
/// и служебные ключи домена самого агента; изменения ТОЛЬКО в этих ключах
/// не триггерят внеочередной DR-слепок. Пополнение списка — правка канона и
/// этого файла.</summary>
public static class PulseKeys
{
    /// <summary>Ключ — пульс: префикс /service/ (Patroni-DCS: leader,
    /// members, sync, initialize, config), префикс /workers/coordination/
    /// (координационные отметки живости воркеров), мастер-ключ HA-контура
    /// /clusters/&lt;C&gt;/shards/&lt;X&gt;/master ЛИБО служебные ключи домена
    /// агента: /etcd/leader, префиксы /etcd/instances/, /etcd/api/ и ключ
    /// /etcd/snapshots (состояние самой выгрузки; иначе собственный статус-put
    /// экспортёра давал бы вечные внеочередные слепки). /etcd/config,
    /// /etcd/nodes/*, /etcd/work, /workers/counts/* — НЕ пульсы.</summary>
    public static bool IsPulse(string key)
        => key.StartsWith("/service/", StringComparison.Ordinal)
           || key.StartsWith("/workers/coordination/", StringComparison.Ordinal)
           || key == "/etcd/leader"
           || key.StartsWith("/etcd/instances/", StringComparison.Ordinal)
           || key.StartsWith("/etcd/api/", StringComparison.Ordinal)
           || key == "/etcd/snapshots"
           || IsHaMasterKey(key);

    // /clusters/<C>/shards/<X>/master: split по '/' даёт 6 элементов с
    // ведущим пустым (["", "clusters", C, "shards", X, "master"]).
    private static bool IsHaMasterKey(string key)
    {
        var parts = key.Split('/');
        return parts.Length == 6
               && parts[1] == "clusters"
               && parts[3] == "shards"
               && parts[5] == "master";
    }
}
