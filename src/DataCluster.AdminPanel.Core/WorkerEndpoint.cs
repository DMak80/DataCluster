namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Элемент последнего списка discovery (GET /api/discovery/nodes,
/// arch/adminpanel/02-etcd-contract.md §4); CertThumbprint — sha256 серта на
/// грани инстанса; null — старая версия не пишет.
/// </summary>
public sealed record WorkerEndpoint(string InstanceId, string Url, long SinceUnix, string? CertThumbprint = null);
