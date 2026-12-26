using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Core.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Каноническая спека управляемого сервиса adminpanel
/// (arch/etcdnode/00-etcd-contract.md §6.1): декларацию контейнера обеспечивает
/// EtcdNode, панель для ремонта использует ту же форму контейнера. Имя контейнера
/// `adminpanel-&lt;i&gt;` — <see cref="ContourServiceName"/>.</summary>
public static class AdminPanelSpecBuilder
{
    public const string ServiceType = "adminpanel";
    public static string Image => BranchImageName.For("datacluster/adminpanel");
    public const int ContainerPort = 8080;
    public const int HostPort = 7080;

    public static string Name(string installationId)
        => ContourServiceName.For(ServiceType, installationId);

    public static ContainerSpec Build(StartupParameters parameters, string installationId)
    {
        var name = Name(installationId);
        // Legacy ADMINPANEL_ETCD__ENDPOINTS__* с предсказуемыми именами удалён;
        // входные точки объявляет seed в /settings/services/adminpanel/env/
        // (arch/etcdnode/00-etcd-contract.md §6.1).
        return new ContainerSpec(
            Image: Image,
            Ports: [new PortMap(ContainerPort, HostPort)],
            Hostname: name,
            Env: new Dictionary<string, string>(StringComparer.Ordinal),
            Cmd: null,
            ResetEntrypoint: false,
            Network: parameters.Network,
            NetworkAliases: [name],
            RestartPolicy: "unless-stopped");
    }
}
