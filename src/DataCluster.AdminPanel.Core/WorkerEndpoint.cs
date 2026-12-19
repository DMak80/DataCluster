namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Живой инстанс API агента EtcdNode: lease-ключ /etcd/api/&lt;id&gt;.
/// CertThumbprint — sha256 серта на грани инстанса; null — старая версия не пишет.
/// </summary>
public sealed record WorkerEndpoint(string InstanceId, string Url, long SinceUnix, string? CertThumbprint = null);
