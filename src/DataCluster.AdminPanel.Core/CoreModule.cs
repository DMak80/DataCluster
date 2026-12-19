using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.Core;

/// <summary>Регистрация AlertEngine и всех девяти правил каталога etcd-контура.</summary>
public static class CoreModule
{
    public static IServiceCollection AddAdminPanelCore(this IServiceCollection services)
    {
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
        return services;
    }
}
