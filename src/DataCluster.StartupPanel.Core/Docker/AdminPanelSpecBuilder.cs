using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Каноническая спека управляемого сервиса adminpanel
/// (arch/etcdnode/00-etcd-contract.md §6.1): декларацию контейнера обеспечивает
/// EtcdNode, панель для ремонта использует ту же форму контейнера.</summary>
public static class AdminPanelSpecBuilder
{
    public const string Name = "adminpanel";
    public const string Image = "datacluster/adminpanel:dev";
    public const int ContainerPort = 8080;
    public const int HostPort = 7080;

    public static ContainerSpec Build(StartupParameters parameters)
    {
        // Legacy ADMINPANEL_ETCD__ENDPOINTS__* с предсказуемыми именами удалён;
        // входные точки объявляет seed в /settings/services/adminpanel/env/
        // (arch/etcdnode/00-etcd-contract.md §6.1).
        return new ContainerSpec(
            Image: Image,
            Ports: [new PortMap(ContainerPort, HostPort)],
            Hostname: Name,
            Env: new Dictionary<string, string>(StringComparer.Ordinal),
            Cmd: null,
            ResetEntrypoint: false,
            Network: parameters.Network,
            NetworkAliases: [Name],
            RestartPolicy: "unless-stopped");
    }
}
