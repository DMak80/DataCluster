using System.Globalization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Managed-член контура: каноническое имя, 64-битный идентификатор ноды
/// (&lt;n&gt;), CreatedRevision из ModRevision записи /etcd/nodes/used/&lt;name&gt;
/// и исходный член etcd (arch/etcdnode/04-placement.md §2.1,
/// 00-etcd-contract.md §1).</summary>
public sealed record ManagedMember(string Name, string NodeId, ulong CreatedRevision, EtcdMember Member);

/// <summary>Классификация member list на managed/external по строгому peer-URL
/// http://etcd-node-&lt;i&gt;-&lt;n&gt;:2380 (&lt;i&gt; == эффективный installation ID)
/// и наличию &lt;name&gt; в append-only реестре /etcd/nodes/used/ (откуда
/// CreatedRevision = Kv.ModRevision). Всё прочее (чужой &lt;i&gt;, старый формат,
/// отсутствие в used, отсутствие installation ID) — external.</summary>
public static class EtcdContourMembers
{
    public static (IReadOnlyList<ManagedMember> Managed, IReadOnlyList<EtcdMember> External) Build(
        IReadOnlyList<EtcdMember> members,
        IReadOnlyList<EtcdNodesParser.UsedName> used,
        ushort? installationId)
    {
        var revisions = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (var u in used)
            revisions.TryAdd(u.Name, u.ModRevision);

        var managed = new List<ManagedMember>();
        var external = new List<EtcdMember>();
        foreach (var m in members)
        {
            if (TryResolve(m, installationId, revisions, out var resolved))
                managed.Add(resolved);
            else
                external.Add(m);
        }

        return (managed, external);
    }

    /// <summary>Разбор одного члена: каноническое имя берётся из peer-URL
    /// (у learner Member.Name может быть пустым), а не из Member.Name.</summary>
    public static bool TryResolve(
        EtcdMember member,
        ushort? installationId,
        IReadOnlyDictionary<string, ulong> usedRevisions,
        out ManagedMember managed)
    {
        if (installationId is { } id)
        {
            foreach (var url in member.PeerUrls)
            {
                if (!EtcdNodeName.TryParsePeerUrl(url, out var parts)) continue;
                if (parts.InstallationId != id) continue;
                if (!usedRevisions.TryGetValue(parts.Name, out var revision)) continue;
                managed = new ManagedMember(
                    parts.Name,
                    parts.NodeId.ToString("x16", CultureInfo.InvariantCulture),
                    revision,
                    member);
                return true;
            }
        }

        managed = null!;
        return false;
    }
}
