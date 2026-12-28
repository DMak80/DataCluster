using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.Core;

/// <summary>Регистрация AlertEngine, девяти правил etcd-контура, 13 правил s3-* и правила канала 2.</summary>
public static class CoreModule
{
    public static IServiceCollection AddAdminPanelCore(this IServiceCollection services)
    {
        services.AddOptions<S3AlertsOptions>().BindConfiguration("AdminPanel:S3Alerts");
        services.AddSingleton<IAlertEngine, AlertEngine>();
        services.AddSingleton<IAlertRule, EtcdUnreachableRule>();
        services.AddSingleton<IAlertRule, EtcdNoQuorumRule>();
        services.AddSingleton<IAlertRule, EtcdEndpointDownRule>();
        services.AddSingleton<IAlertRule, EtcdAlarmRule>();
        services.AddSingleton<IAlertRule, SnapshotStaleRule>();
        services.AddSingleton<IAlertRule, EtcdSnapshotExportFailedRule>();
        services.AddSingleton<IAlertRule, EtcdSnapshotExportStaleRule>();
        services.AddSingleton<IAlertRule, WorkerApiUnreachableRule>();
        services.AddSingleton<IAlertRule, WorkerUnhealthyRule>();
        services.AddSingleton<IAlertRule, S3ClusterNotInitializedRule>();
        services.AddSingleton<IAlertRule, S3ClusterToRemoveRule>();
        services.AddSingleton<IAlertRule, S3NodeNotRunningRule>();
        services.AddSingleton<IAlertRule, S3EndpointsMissingRule>();
        services.AddSingleton<IAlertRule, S3ConnectivityDegradedRule>();
        services.AddSingleton<IAlertRule, S3ConnectivityDownRule>();
        services.AddSingleton<IAlertRule, S3SyncLaggingRule>();
        services.AddSingleton<IAlertRule, S3SyncDivergedRule>();
        services.AddSingleton<IAlertRule, S3SyncStaleRule>();
        services.AddSingleton<IAlertRule, S3NodeDiskUsageHighRule>();
        services.AddSingleton<IAlertRule, S3NodesSameHostRule>();
        services.AddSingleton<IAlertRule, S3NodeNotInMeshRule>();
        services.AddSingleton<IAlertRule, S3KeyMalformedRule>();
        services.AddSingleton<IAlertRule, S3WorkerApiUnreachableRule>();
        return services;
    }
}
