namespace DataCluster.EtcdNode.Core;

/// <summary>Локальный том слепков (arch/etcdnode/02-snapshots.md §2).
/// Слепком считается ТОЛЬКО файл под каноническим именем: прочие файлы по
/// маске — сироты (остатки краха), они не выгружаются и вычищаются первыми.
/// Владелец каталога — SnapshotJob; агент переименовывает снятый файл и
/// убирает покрытое.</summary>
public static class SnapshotVolume
{
    /// <summary>Маска файлов слепков (её же держит локальная ретенция
    /// SnapshotJob).</summary>
    public const string LocalMask = "snapshot-*.db";

    /// <summary>Канонические файлы слепков каталога по возрастанию имени
    /// (Ordinal): последний — новейший. Полные пути.</summary>
    public static IReadOnlyList<string> CanonicalFiles(string dir) =>
        MaskFiles(dir)
            .Where(p => EtcdSnapshotName.TryParse(Path.GetFileName(p), out _, out _, out _))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Новейший канонический слепок каталога; null — слепков нет.</summary>
    public static string? LatestCanonicalFile(string dir) =>
        CanonicalFiles(dir) is { Count: > 0 } files ? files[^1] : null;

    /// <summary>Файлы по маске БЕЗ канонического имени — сироты. Полные пути.</summary>
    public static IReadOnlyList<string> Orphans(string dir) =>
        MaskFiles(dir)
            .Where(p => !EtcdSnapshotName.TryParse(Path.GetFileName(p), out _, out _, out _))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Уборка сирот: каждый удалённый даёт WARN с именем файла.
    /// Ошибка удаления — WARN и продолжаем, не бросаем. Возврат — сколько
    /// файлов удалено.</summary>
    public static int CleanupOrphans(string dir, Action<string>? warn = null)
    {
        var removed = 0;
        foreach (var path in Orphans(dir))
        {
            if (Remove(path, warn))
                removed++;
            warn?.Invoke($"removing orphan snapshot part {Path.GetFileName(path)}");
        }
        return removed;
    }

    /// <summary>Уборка покрытых: канонические слепки со временем снятия не
    /// позже покрытия (taken &lt;= coveredTakenUnix). coveredTakenUnix = null —
    /// уборки нет. Ошибка удаления — WARN и продолжаем, не бросаем. Возврат —
    /// сколько файлов удалено.</summary>
    public static int CleanupCovered(string dir, long? coveredTakenUnix, Action<string>? warn = null)
    {
        if (coveredTakenUnix is not { } covered)
            return 0;
        var removed = 0;
        foreach (var path in CanonicalFiles(dir))
        {
            if (!EtcdSnapshotName.TryParse(Path.GetFileName(path), out var taken, out _, out _)
                || taken > covered)
                continue;
            if (Remove(path, warn))
                removed++;
        }
        return removed;
    }

    // Удаление одного файла: сбой — WARN с диагностикой и продолжаем
    // (уборка не имеет права валить тик агента).
    private static bool Remove(string path, Action<string>? warn)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"cannot remove snapshot file {Path.GetFileName(path)}: {e.Message}");
            return false;
        }
    }

    private static IReadOnlyList<string> MaskFiles(string dir)
    {
        if (!Directory.Exists(dir))
            return [];
        var files = Directory.GetFiles(dir, LocalMask, SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }
}
