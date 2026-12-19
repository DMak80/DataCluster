namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-endpoint-down (warning): endpoint из настроек недоступен.</summary>
public sealed class EtcdEndpointDownRule : IAlertRule
{
    public const string KindName = "etcd-endpoint-down";

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var endpoint in snapshot.EtcdStatus.Endpoints.Where(e => !e.Reachable))
            yield return new Alert(
                $"{KindName}:{endpoint.Url}",
                AlertSeverity.Warning,
                KindName,
                endpoint.Url,
                $"etcd endpoint unavailable: {endpoint.Url}",
                new Dictionary<string, string> { ["errors"] = string.Join("; ", endpoint.Errors) },
                null,
                "etcd endpoint not responding: the panel reads with failover over live endpoints, but quorum and performance depend on all members",
                AlertRemedy.OperatorRunbook,
                "check the etcd containers and the network; an endpoint taken out of the cluster must be removed from ADMINPANEL_ETCD__ENDPOINTS");
    }
}
