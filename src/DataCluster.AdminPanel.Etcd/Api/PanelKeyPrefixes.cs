namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>Точный набор префиксов чтения ключей (arch/adminpanel/02-etcd-contract.md §2).</summary>
public static class PanelKeyPrefixes
{
    public static IReadOnlyList<string> All { get; } =
    [
        "/etcd/config",
        "/etcd/nodes/",
        "/etcd/snapshots",
        "/settings/services/",
        "/settings/adminpanel/",
        "/settings/docker/network",
        "/workers/api_tls/",
        "/s3/clusters/",
    ];
}
