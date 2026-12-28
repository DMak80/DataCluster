using DataCluster.Shared.Core.DI;

namespace DataCluster.AdminPanel.Core;

/// <summary>Пороги алертов S3-домена (секция AdminPanel:S3Alerts, arch/adminpanel/processes/q-s3-alerts.md §1).</summary>
[Config("AdminPanel:S3Alerts")]
public sealed class S3AlertsOptions
{
    /// <summary>Допустимый возраст sync.checked_unix для s3-sync-stale, сек.</summary>
    public int SyncStaleSec { get; set; } = 300;

    /// <summary>Порог доли занятости диска usage.used_bytes/usage.total_bytes для s3-node-disk-usage-high, %.</summary>
    public int DiskUsagePercent { get; set; } = 85;

    /// <summary>Льготный интервал свежего PROVISIONING кластера для s3-node-not-running, сек.</summary>
    public int ProvisioningGraceSec { get; set; } = 60;
}
