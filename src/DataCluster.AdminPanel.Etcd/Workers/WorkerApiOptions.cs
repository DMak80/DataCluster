using DataCluster.Shared.Core.DI;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>Настройки обращений панели в API агентов EtcdNode (AdminPanel:Workers).</summary>
[Config("AdminPanel:Workers")]
public sealed class WorkerApiOptions
{
    /// <summary>Таймаут одного HTTP-вызова (failover перебирает следующие ключи).</summary>
    public int TimeoutSec { get; set; } = 10;

    /// <summary>Выключатель опроса /healthz агентов.</summary>
    public bool HealthEnabled { get; set; } = true;

    /// <summary>Интервал опроса /healthz, сек; &lt;= 0 — дефолт 15.</summary>
    public int HealthIntervalSec { get; set; } = 15;
}
