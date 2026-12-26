using System.Globalization;

namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Ветка /workers/counts/&lt;type&gt; и формат значения — строковое целое ≥ 0
/// (arch/etcdnode/00-etcd-contract.md §1, §6.2).</summary>
public static class WorkerCountKeys
{
    public const string Prefix = "/workers/counts/";

    public static string CountKey(string type) => $"{Prefix}{type}";

    public static bool TryParseCount(string raw, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(raw))
            return false;

        foreach (var c in raw)
        {
            if (c < '0' || c > '9')
                return false;
        }

        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out count) && count >= 0;
    }
}
