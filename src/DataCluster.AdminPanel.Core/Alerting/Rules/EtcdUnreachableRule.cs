namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-unreachable (critical): consecutiveFailures ≥ 2 тиков.</summary>
public sealed class EtcdUnreachableRule : IAlertRule
{
    public const string KindName = "etcd-unreachable";
    public const int Threshold = 2;

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var failures = snapshot.EtcdStatus.ConsecutiveFailures;
        if (failures < Threshold)
            yield break;

        yield return new Alert(
            $"{KindName}:etcd",
            AlertSeverity.Critical,
            KindName,
            "etcd",
            $"etcd unreachable: {failures} consecutive failed ticks",
            new Dictionary<string, string> { ["consecutiveFailures"] = failures.ToString() },
            SinceUnix: null,
            Hint: "all etcd endpoints are unreachable: the panel keeps serving stale data and cannot see contract changes; etcd is the single source of truth and must be reachable",
            Remedy: AlertRemedy.OperatorRunbook,
            RemedyText: "check the etcd containers and the network of the contour; after recovery the refresher picks up data on its own");
    }
}
