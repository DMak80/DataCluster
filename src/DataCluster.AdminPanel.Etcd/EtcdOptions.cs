using DataCluster.Shared.Core.DI;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>Настройки тика панели (AdminPanel:Etcd): интервал опроса API EtcdNode.</summary>
[Config("AdminPanel:Etcd")]
public sealed class EtcdOptions
{
    /// <summary>Тик refresher/настроек; &lt;= 0 — fallback 3 c.</summary>
    public double RefreshIntervalSeconds { get; set; } = 3;
}
