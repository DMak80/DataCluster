using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Спецификация managed-узла etcd-node-&lt;k&gt; (arch/etcdnode/04-placement.md §2):
/// CMD образа — supervisord; ETCD_ARGS — флаги etcd; env — минимальный
/// (ETCD_ARGS + роль), конфигурация агента — /settings/** в etcd
/// (arch/etcdnode/01-agent.md §3).</summary>
public static class EtcdNodeSpecBuilder
{
    public static (string[] Cmd, IReadOnlyDictionary<string, string> Env) Build(
        int k, EtcdProvisioningOptions options, string? initialCluster = null)
    {
        // client advertise — имя узла сети контура (arch/etcdnode/04-placement.md):
        // публикаций нет, наружных host-адресов нет.
        var clientAdvertise = $"http://etcd-node-{k}:2379";
        var args = new List<string>
        {
            $"--name=etcd-node-{k}",
            "--data-dir=/etcd-data",
            "--listen-peer-urls=http://0.0.0.0:2380",
            "--listen-client-urls=http://0.0.0.0:2379",
            $"--initial-advertise-peer-urls=http://etcd-node-{k}:2380",
            $"--advertise-client-urls={clientAdvertise}",
            "--initial-cluster-state=existing",
        };
        if (initialCluster is { Length: > 0 }) args.Add($"--initial-cluster={initialCluster}");
        args.AddRange([
            "--heartbeat-interval=250",
            "--election-timeout=2000",
            "--auto-compaction-retention=1",
            "--quota-backend-bytes=8589934592",
        ]);

        // Минимальный env managed-узла (arch/etcdnode/01-agent.md §3): РОВНО
        // ETCD_ARGS + ETCDNODE_ROLE=managed. Имя узла/advertise-URL агент
        // вычисляет из hostname контейнера (спека — ContainerSpec.Hostname =
        // имени узла); остальная конфигурация — /settings/** в etcd.
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ETCD_ARGS"] = string.Join(' ', args),
            ["ETCDNODE_ROLE"] = "managed",
        };
        return ([], env); // Cmd пуст: контейнер стартует CMD образа (supervisord)
    }

    public static string InitialCluster(IReadOnlyList<EtcdMember> members, int k)
    {
        var entries = members
            .Where(m => m.Name is { Length: > 0 })
            .Select(m => $"{m.Name}={m.PeerUrls.FirstOrDefault()}")
            .Where(e => !e.EndsWith("=", StringComparison.Ordinal))
            .Append($"etcd-node-{k}=http://etcd-node-{k}:2380");
        return string.Join(",", entries.Distinct(StringComparer.Ordinal));
    }
}
