namespace DataCluster.EtcdNode.Core;

/// <summary>Чистый отбор ретенции S3-выгрузки etcd: из листинга префикса etcd/
/// выбирает канонические объекты слепков (EtcdSnapshotName) старше последних
/// retentionObjects (сортировка Key по Ordinal = хронология: штамп снятия, затем
/// ревизия). Guard'ы — единственный список канона (документ pg вне скоупа):
/// текущий объект выгрузки, объект с максимальным LastModified (часы узла
/// откатились — свежайший по серверным часам S3 выживает) и объекты не старее
/// последнего покрытия (last_object). Ключи вне канонического формата не
/// удаляются и не участвуют в счёте (V11).</summary>
public static class EtcdExportRetention
{
    public const string Prefix = "etcd/";

    /// <summary>Ключи к удалению: канонические объекты вне последних
    /// retentionObjects, за вычетом guard'ов. retentionObjects &lt; 1 — удалять
    /// нечего (ретенция не настроена).</summary>
    public static IReadOnlyList<string> Select(
        IReadOnlyList<EtcdS3Object> objects, int retentionObjects,
        string? currentKey = null, string? lastObjectKey = null)
    {
        if (retentionObjects < 1)
            return [];

        // Только канонические ключи нашего префикса: посторонние/старый формат
        // не наблюдаем (V11).
        var canonical = objects
            .Where(o => EtcdSnapshotName.TryParseKey(o.Key, out _, out _, out _))
            .OrderBy(o => o.Key, StringComparer.Ordinal)
            .ToList();
        if (canonical.Count <= retentionObjects)
            return [];

        // Ключи-победители максимума LastModified — под guard'ом (все, кто на максимуме).
        var maxModified = canonical.Max(o => o.LastModified);

        var stale = new List<string>();
        foreach (var o in canonical.Take(canonical.Count - retentionObjects))
        {
            if (currentKey is not null && string.Equals(o.Key, currentKey, StringComparison.Ordinal))
                continue;
            if (o.LastModified == maxModified)
                continue;
            // Объект НЕ старее последнего покрытия защищён: сравнение именно >=
            // (last_object почти максимум листинга, при <= ретенция стала бы no-op).
            if (lastObjectKey is not null && string.CompareOrdinal(o.Key, lastObjectKey) >= 0)
                continue;
            stale.Add(o.Key);
        }

        return stale;
    }
}
