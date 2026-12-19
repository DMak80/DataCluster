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
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var k = 1; k <= parameters.NodeCount; k++)
            env[$"ADMINPANEL_ETCD__ENDPOINTS__{k - 1}"] = $"http://etcd-node-{k}:2379";

        return new ContainerSpec(
            Image: Image,
            Ports: [new PortMap(ContainerPort, HostPort)],
            Hostname: Name,
            Env: env,
            Cmd: null,
            ResetEntrypoint: false,
            Network: parameters.Network,
            NetworkAliases: [Name],
            RestartPolicy: "unless-stopped");
    }
}
