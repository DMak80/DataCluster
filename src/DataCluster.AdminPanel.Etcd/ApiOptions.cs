using DataCluster.Shared.Core.DI;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>Входные точки API EtcdNode из env декларации (AdminPanel:Api).</summary>
[Config("AdminPanel:Api")]
public sealed class ApiOptions
{
    /// <summary>Входные точки API EtcdNode: ADMINPANEL_API__ENDPOINTS__0..N.</summary>
    public string[] Endpoints { get; set; } = [];
}
