namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>worker-api-unreachable (critical): нет живых /etcd/api/*; target etcdnode.</summary>
public sealed class WorkerApiUnreachableRule : IAlertRule
{
    public const string KindName = "worker-api-unreachable";

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        if (snapshot.WorkerEndpoints.Count > 0)
            yield break;

        yield return new Alert(
            $"{KindName}:etcdnode",
            AlertSeverity.Critical,
            KindName,
            "etcdnode",
            "EtcdNode API unreachable: no live /etcd/api/ keys — contour membership mutations return 503; data reads are unaffected",
            null,
            null,
            Hint: "each agent writes its lease key at startup; no key = no agent started or all died ≤15 s ago",
            Remedy: AlertRemedy.OperatorRunbook,
            RemedyText: "start the etcdNode containers and check their /healthz and the API advertise URL");
    }
}
