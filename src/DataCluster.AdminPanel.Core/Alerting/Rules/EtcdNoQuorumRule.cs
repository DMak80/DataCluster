namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-no-quorum (critical): raft-признаки отсутствия лидера.</summary>
public sealed class EtcdNoQuorumRule : IAlertRule
{
    public const string KindName = "etcd-no-quorum";

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        if (!snapshot.EtcdStatus.QuorumSuspected)
            yield break;

        yield return new Alert(
            $"{KindName}:etcd",
            AlertSeverity.Critical,
            KindName,
            "etcd",
            "suspected loss of etcd quorum (raft without a leader)",
            new Dictionary<string, string>
            {
                ["errors"] = string.Join("; ", snapshot.EtcdStatus.Endpoints.SelectMany(e => e.Errors)),
            },
            null,
            "raft signs of a missing leader: writes fail on all members — declarations and panel data will stall; the etcd cluster must keep a majority",
            AlertRemedy.OperatorRunbook,
            "restore quorum (restart failed members; if the majority is lost — restore etcd from a snapshot)");
    }
}
