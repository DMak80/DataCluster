namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-snapshot-export-failed (critical): статус DR-выгрузки FAILED.</summary>
public sealed class EtcdSnapshotExportFailedRule : IAlertRule
{
    public const string KindName = "etcd-snapshot-export-failed";

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var export = snapshot.SnapshotExport;
        if (export is not { State: "FAILED" })
            yield break;

        yield return new Alert(
            KindName,
            AlertSeverity.Critical,
            KindName,
            "etcd",
            $"etcd snapshot export to S3 failed: {export.Error ?? "no reason"}",
            new Dictionary<string, string>
            {
                ["state"] = "FAILED",
                ["lastUploadedUnix"] = export.LastUploadedUnix?.ToString() ?? string.Empty,
            },
            null,
            "control plane is not protected against host loss — etcd snapshot export to S3 failed",
            AlertRemedy.OperatorRunbook,
            "check the etcd-backup S3 target and the status key /etcd/snapshots; the EtcdNode agent retries on its snapshot interval");
    }
}
