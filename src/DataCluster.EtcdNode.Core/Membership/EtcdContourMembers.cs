using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Managed-член контура: номер узла из peer-URL-паттерна + исходный член.</summary>
public sealed record ManagedMember(int K, EtcdMember Member);

/// <summary>Разбор member list (arch/etcdnode/04-placement.md §3): каноническая форма peer-URL
/// managed-узла — константа http://etcd-node-<k>:2380 (по ней панель
/// классифицирует managed/external); чек стенда матчит по host-префиксу
/// "http://etcd-node-" — намеренно шире канона (ловит managed-looking URL
/// с отклонившимся портом); сам парсер намеренно консервативен — берёт подстроку
/// "/etcd-node-<k>:" с любым scheme/портом, это механика ДОВОДКИ состава
/// (член, отклонившийся от канонической адресации, воркер всё равно обслужит),
/// имя члена не дискриминант; прочие — external.</summary>
public static class EtcdContourMembers
{
    public const string NamePrefix = "etcd-node-";

    public static (IReadOnlyList<ManagedMember> Managed, IReadOnlyList<EtcdMember> External) Build(
        IReadOnlyList<EtcdMember> members)
    {
        var managed = new List<ManagedMember>();
        var external = new List<EtcdMember>();
        foreach (var m in members)
        {
            var k = ParseK(m);
            if (k is { } number)
                managed.Add(new ManagedMember(number, m));
            else
                external.Add(m);
        }

        return (managed, external);
    }

    // Номер <k> из peer-URL ".../etcd-node-<k>:..." (int; битовый — null → external).
    public static int? ParseK(EtcdMember member)
    {
        foreach (var url in member.PeerUrls)
        {
            var idx = url.IndexOf($"/{NamePrefix}", StringComparison.Ordinal);
            if (idx < 0)
                continue;
            var rest = url[(idx + 1 + NamePrefix.Length)..];
            var colon = rest.IndexOf(':');
            if (colon <= 0)
                continue;
            return int.TryParse(rest[..colon], out var k) && k > 0 ? k : null;
        }

        return null;
    }
}
