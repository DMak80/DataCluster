using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Имя managed-узла etcd-node-&lt;i&gt;-&lt;n&gt; (ровно три части, без k;
/// единственное место формата — arch/etcdnode/04-placement.md §2.1):
/// &lt;i&gt; — 16-битный идентификатор установки (4 строчных hex),
/// &lt;n&gt; — 64-битный случайный идентификатор ноды (16 строчных hex).</summary>
public static class EtcdNodeName
{
    public const string Prefix = "etcd-node-";
    private const string PeerPrefix = "http://";
    private const string PeerSuffix = ":2380";

    private static readonly Regex NameRegex = new(
        @"^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public sealed record Parts(ushort InstallationId, ulong NodeId, string Name);

    /// <summary>Каноническая сборка имени из идентификатора установки и ноды.</summary>
    public static string Format(ushort installationId, ulong nodeId)
        => $"{Prefix}{installationId.ToString("x4", CultureInfo.InvariantCulture)}-{nodeId.ToString("x16", CultureInfo.InvariantCulture)}";

    /// <summary>Проверка строгого формата имени; при несовпадении parts = null.</summary>
    public static bool TryParse(string name, out Parts parts)
    {
        if (name is not null)
        {
            var match = NameRegex.Match(name);
            if (match.Success
                && ushort.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var installationId)
                && ulong.TryParse(match.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var nodeId))
            {
                parts = new Parts(installationId, nodeId, name);
                return true;
            }
        }

        parts = null!;
        return false;
    }

    /// <summary>Строгий peer-URL managed-узла http://&lt;name&gt;:2380; host
    /// проверяется полным форматом имени (04-placement.md §2.1, §3).</summary>
    public static bool TryParsePeerUrl(string url, out Parts parts)
    {
        if (url is not null
            && url.StartsWith(PeerPrefix, StringComparison.Ordinal)
            && url.EndsWith(PeerSuffix, StringComparison.Ordinal)
            && url.Length > PeerPrefix.Length + PeerSuffix.Length)
        {
            var host = url[PeerPrefix.Length..^PeerSuffix.Length];
            return TryParse(host, out parts);
        }

        parts = null!;
        return false;
    }

    /// <summary>Разбор значения /settings/etcdnode/installationId: ровно 4 строчных hex.</summary>
    public static bool TryParseInstallationId(string? value, out ushort installationId)
    {
        if (value is { Length: 4 }
            && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && ushort.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out installationId))
            return true;

        installationId = 0;
        return false;
    }

    /// <summary>Разбор имени docker-объекта (&lt;name&gt; | &lt;name&gt;-data |
    /// &lt;name&gt;-snapshots) с проверкой &lt;i&gt; == эффективный installation ID.
    /// Формат проверяется только здесь — через <see cref="TryParse"/>.</summary>
    internal static bool TryParseDockerObjectName(string name, ushort installationId, out Parts parts)
    {
        var baseName = name.EndsWith("-data", StringComparison.Ordinal)
            ? name[..^5]
            : name.EndsWith("-snapshots", StringComparison.Ordinal) ? name[..^10] : name;
        if (TryParse(baseName, out parts) && parts.InstallationId == installationId)
            return true;
        parts = null!;
        return false;
    }

    /// <summary>Генерация нового случайного имени: 8 байт CSPRNG → ulong (x16),
    /// до 16 попыток против occupiedNames; при исчерпании — transient-ошибка тика.</summary>
    public static string Generate(ushort installationId, IReadOnlyCollection<string> occupiedNames)
    {
        var occupied = new HashSet<string>(occupiedNames, StringComparer.Ordinal);
        for (var attempt = 0; attempt < 16; attempt++)
        {
            var nodeId = BinaryPrimitives.ReadUInt64BigEndian(RandomNumberGenerator.GetBytes(8));
            var name = Format(installationId, nodeId);
            if (occupied.Add(name))
                return name;
        }

        throw new InvalidOperationException(
            "не удалось сгенерировать уникальное имя managed-узла за 16 попыток");
    }
}
