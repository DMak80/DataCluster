namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>snapshot-stale (warning): BuiltAtUtc старше 3×RefreshInterval.</summary>
public sealed class SnapshotStaleRule : IAlertRule
{
    public const string KindName = "snapshot-stale";
    public const double Multiplier = 3;

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var threshold = TimeSpan.FromSeconds(Multiplier * context.RefreshIntervalSeconds);
        var age = context.NowUtc - snapshot.BuiltAtUtc;
        if (age <= threshold)
            yield break;

        yield return new Alert(
            $"{KindName}:snapshot",
            AlertSeverity.Warning,
            KindName,
            "snapshot",
            $"snapshot is stale: age {(long)age.TotalSeconds} s exceeds threshold {(long)threshold.TotalSeconds} s",
            new Dictionary<string, string>
            {
                ["ageSeconds"] = ((long)age.TotalSeconds).ToString(),
                ["thresholdSeconds"] = ((long)threshold.TotalSeconds).ToString(),
                ["builtAtUnix"] = snapshot.BuiltAtUtc.ToUnixTimeSeconds().ToString(),
            },
            null,
            "panel snapshot has not been refreshed for more than 3 ticks: UI and alerts may be inaccurate",
            AlertRemedy.OperatorRunbook,
            "check the etcd contour (endpoints/quorum/alarms) — the refresher recovers on its own after etcd is restored");
    }
}
