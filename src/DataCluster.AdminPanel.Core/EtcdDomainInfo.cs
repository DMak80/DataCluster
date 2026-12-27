namespace DataCluster.AdminPanel.Core;

/// <summary>Домен EtcdNode: декларация состава, managed-узлы /etcd/nodes/* и реестр имён /etcd/nodes/used/*.</summary>
public sealed record EtcdDomainInfo(
    int? DeclaredNodes,
    long? CreatedUnix,
    IReadOnlyList<ManagedNodeView> Nodes,
    IReadOnlySet<string>? UsedNames = null);

/// <summary>Managed-узел: 64-битный идентификатор ноды &lt;n&gt; (16 строчных hex),
/// состояние, размещение (arch/etcdnode/00-etcd-contract.md §1).</summary>
public sealed record ManagedNodeView(string NodeId, string? State, string? PlacedOn);
