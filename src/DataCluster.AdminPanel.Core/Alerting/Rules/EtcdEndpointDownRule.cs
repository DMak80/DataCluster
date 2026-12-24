namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-endpoint-down (warning): endpoint из cluster/maintenance (EtcdStatus.Endpoints) недоступен.</summary>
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
                $"etcd member unavailable: {endpoint.Url}",
                new Dictionary<string, string> { ["errors"] = string.Join("; ", endpoint.Errors) },
                null,
                "etcd member not responding: the panel reads via EtcdNode API, but quorum and performance depend on all members",
                AlertRemedy.OperatorRunbook,
                "check the etcd containers and the network; an endpoint taken out of the cluster must leave the cluster membership (member list), not panel settings");
    }
}
