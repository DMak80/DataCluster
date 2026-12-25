using System.Globalization;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Разбор листов /etcd/nodes/&lt;n&gt;/{state,placed_on} и текущего
/// реестра /etcd/nodes/used/&lt;name&gt; (arch/etcdnode/00-etcd-contract.md §1):
/// &lt;n&gt; — 64-битный идентификатор ноды (16 строчных hex);
/// Kv[] префикса → узлы/имена; толерантно (битые идентификаторы/чужие листы —
/// игнор, значения — raw-строки с обрезкой кавычек JSON-строк).</summary>
public static class EtcdNodesParser
{
    public sealed record ManagedNodeState(string NodeId, string? State, string? PlacedOn);

    /// <summary>Запись текущего реестра выданных имён: полное имя, идентификатор
    /// ноды &lt;n&gt; (из значения ключа) и CreatedRevision = ModRevision
    /// однократной NotExists-записи /etcd/nodes/used/&lt;name&gt;.</summary>
    public sealed record UsedName(string Name, string NodeId, ulong ModRevision);

    public static IReadOnlyList<ManagedNodeState> Parse(IReadOnlyList<Kv> kvs)
    {
        var nodes = new Dictionary<string, ManagedNodeState>(StringComparer.Ordinal);
        foreach (var kv in kvs)
        {
            // Схема: /etcd/nodes/<n>/<leaf> (5 сегментов); segments[3]="used"
            // (реестр имён) не проходит проверку 16-hex и узлом не становится.
            var segments = kv.Key.Split('/');
            if (segments.Length != 5 || segments[1] != "etcd" || segments[2] != "nodes")
                continue;
            if (!IsNodeId(segments[3]))
                continue;
            var value = string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim().Trim('"');
            var leaf = segments[4];
            // Узел рождается только листами state/placed_on — unknown-лист
            // (например, /etcd/nodes/<n>/usage) не ошибка и узла НЕ создаёт.
            var current = nodes.TryGetValue(segments[3], out var existing)
                ? existing
                : new ManagedNodeState(segments[3], null, null);
            switch (leaf)
            {
                case "state":
                    nodes[segments[3]] = current with { State = value };
                    break;
                case "placed_on":
                    nodes[segments[3]] = current with { PlacedOn = value };
                    break;
            }
        }

        return nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal).ToList();
    }

    /// <summary>Разбор /etcd/nodes/used/&lt;name&gt;: имя, &lt;n&gt; из значения
    /// (с фоллбеком на разбор имени) и ModRevision записи.</summary>
    public static IReadOnlyList<UsedName> ParseUsed(IReadOnlyList<Kv> kvs)
    {
        var used = new List<UsedName>();
        foreach (var kv in kvs)
        {
            var segments = kv.Key.Split('/');
            if (segments.Length != 5 || segments[1] != "etcd" || segments[2] != "nodes"
                || segments[3] != "used" || segments[4].Length == 0)
                continue;
            var name = segments[4];
            var raw = kv.Value?.Trim().Trim('"') ?? string.Empty;
            string nodeId;
            if (IsNodeId(raw))
                nodeId = raw;
            else if (EtcdNodeName.TryParse(name, out var parts))
                nodeId = parts.NodeId.ToString("x16", CultureInfo.InvariantCulture);
            else
                nodeId = string.Empty;
            used.Add(new UsedName(name, nodeId, kv.ModRevision));
        }

        return used.OrderBy(u => u.ModRevision).ThenBy(u => u.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>64-битный идентификатор ноды из имени: ровно 16 строчных hex.</summary>
    public static bool IsNodeId(string? value)
        => value is { Length: 16 } && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}
