namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>worker-api-unreachable (critical): последний список discovery пуст; target etcdnode.</summary>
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
            "EtcdNode API unreachable: discovery list is empty — data reads (keys/cluster) and contour membership mutations/config proxy return 503; snapshot stays previous",
            null,
            null,
            Hint: "no live EtcdNode API endpoints in discovery list — all entry points unanswered",
            Remedy: AlertRemedy.OperatorRunbook,
            RemedyText: "start the etcdNode containers and check their /healthz and the API advertise URL");
    }
}
