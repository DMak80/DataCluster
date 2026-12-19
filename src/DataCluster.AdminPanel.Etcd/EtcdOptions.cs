using DataCluster.Shared.Core.DI;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>[Config]-POCO etcd-подключения: секция AdminPanel:Etcd.</summary>
[Config("AdminPanel:Etcd")]
public sealed class EtcdOptions
{
    /// <summary>HTTP JSON gateway endpoints, напр. "http://etcd-node-1:2379".</summary>
    public string[] Endpoints { get; set; } = [];

    /// <summary>Тик снапшота; &lt;= 0 — fallback 3 c.</summary>
    public double RefreshIntervalSeconds { get; set; } = 3;

    /// <summary>Таймаут HTTP-запроса к одному endpoint; &lt;= 0 — fallback 2 c.</summary>
    public double RequestTimeoutSeconds { get; set; } = 2;
}
