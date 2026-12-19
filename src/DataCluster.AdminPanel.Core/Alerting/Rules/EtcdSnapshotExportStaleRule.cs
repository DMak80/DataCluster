namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-snapshot-export-stale (warning): last_uploaded_unix старше interval_min.</summary>
public sealed class EtcdSnapshotExportStaleRule : IAlertRule
{
    public const string KindName = "etcd-snapshot-export-stale";
    public const int DefaultIntervalMin = 60;

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var export = snapshot.SnapshotExport;
        if (export is null)
            yield break;

        var intervalMin = export.IntervalMin ?? DefaultIntervalMin;
        var nowUnix = context.NowUtc.ToUnixTimeSeconds();
        if (export.LastUploadedUnix is { } uploaded && nowUnix - uploaded <= (long)intervalMin * 60)
            yield break;

        var message = export.LastUploadedUnix is { } last
            ? $"etcd snapshot export silent for {nowUnix - last} s — threshold {intervalMin} min"
            : "no successful etcd snapshot export yet";
        yield return new Alert(
            KindName,
            AlertSeverity.Warning,
            KindName,
            "etcd",
            message,
            new Dictionary<string, string>
            {
                ["intervalMin"] = intervalMin.ToString(),
                ["lastUploadedUnix"] = export.LastUploadedUnix?.ToString() ?? string.Empty,
            },
            null,
            "etcd snapshot export is silent: control-plane changes are protected only in the clustered store; every scheduled snapshot must reach the etcd-backups bucket",
            AlertRemedy.OperatorRunbook,
            "check the EtcdNode agents and the status key /etcd/snapshots");
    }
}
