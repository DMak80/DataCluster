using System.Globalization;

namespace DataCluster.EtcdNode.Core;

/// <summary>Каноническое имя DR-слепка etcd — единственный носитель формата:
/// etcd/snapshot-&lt;yyyyMMdd-HHmmss&gt;Z-r&lt;20 цифр&gt;-s&lt;64 hex&gt;-ok.db.
/// В имени: время снятия UTC, ревизия etcd, SHA-256 содержимого файла и
/// признак полноты снятия. Ключ — чистая функция (время, ревизия, хеш) и
/// штамп снятия SnapshotJob (snapshot-&lt;yyyyMMdd-HHmmss&gt;.db) каноническим
/// именем не является. Разбор — по фиксированным позициям и длинам (без
/// регулярок): ключ вне грамматики — не слепок (ретенция/восстановление его
/// не выбирают).</summary>
public static class EtcdSnapshotName
{
    /// <summary>Префикс ключей слепков в bucket'е.</summary>
    public const string KeyPrefix = "etcd/";

    // Литералы грамматики (позиции/длины фиксированы каноном).
    private const string FilePrefix = "snapshot-";
    private const string StateSuffix = "-ok.db";
    private const string StampFormat = "yyyyMMdd-HHmmss";
    private const int FilePrefixLength = 9;  // "snapshot-"
    private const int StampLength = 15;      // yyyyMMdd-HHmmss
    private const int RevisionLength = 20;   // ровно 20 десятичных цифр с ведущими нулями
    private const int HashLength = 64;       // ровно 64 hex в нижнем регистре
    private const int StateSuffixLength = 6; // "-ok.db"

    // Длина имени/ключа выводится из грамматики — разбор проверяет её одним
    // сравнением (никаких скользящих поисков разделителей).
    private const int FileNameLength =
        FilePrefixLength + StampLength + 1 /* Z */ + 2 /* -r */ + RevisionLength
        + 2 /* -s */ + HashLength + StateSuffixLength;

    private const int KeyLength = 5 /* "etcd/" */ + FileNameLength;

    /// <summary>Канонический ключ объекта: время снятия (Unix, UTC) →
    /// yyyyMMdd-HHmmss, ревизия → 20 цифр, хеш → нижний hex.</summary>
    public static string BuildKey(long takenUnix, long revision, string sha256Hex)
    {
        var stamp = DateTimeOffset.FromUnixTimeSeconds(takenUnix).UtcDateTime
            .ToString(StampFormat, CultureInfo.InvariantCulture);
        var rev = revision.ToString("D20", CultureInfo.InvariantCulture);
        return string.Concat(
            KeyPrefix, FilePrefix, stamp, "Z-r", rev, "-s", sha256Hex.ToLowerInvariant(), StateSuffix);
    }

    /// <summary>Разбор КЛЮЧА bucket'а (с префиксом etcd/): каноническое имя и
    /// только оно; чужой ключ/другая грамматика → false.</summary>
    public static bool TryParseKey(
        string key, out long takenUnix, out long revision, out string sha256Hex)
    {
        takenUnix = 0;
        revision = 0;
        sha256Hex = "";
        if (key.Length != KeyLength || !key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            return false;
        return TryParse(key[KeyPrefix.Length..], out takenUnix, out revision, out sha256Hex);
    }

    /// <summary>Разбор ИМЕНИ файла слепка (без префикса etcd/): строго
    /// snapshot-&lt;yyyyMMdd-HHmmss&gt;Z-r&lt;20 цифр&gt;-s&lt;64 hex&gt;-ok.db,
    /// конец строки. Штамп SnapshotJob здесь НЕ разбирается.</summary>
    public static bool TryParse(
        string fileName, out long takenUnix, out long revision, out string sha256Hex)
    {
        takenUnix = 0;
        revision = 0;
        sha256Hex = "";
        if (fileName.Length != FileNameLength
            || !fileName.StartsWith(FilePrefix, StringComparison.Ordinal))
            return false;

        var pos = FilePrefixLength;

        // Время снятия — UTC (Z); невалидная календарная дата → не канон.
        if (!DateTimeOffset.TryParseExact(
                fileName.Substring(pos, StampLength), StampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var taken))
            return false;
        pos += StampLength;

        if (fileName[pos] != 'Z')
            return false;
        pos++;
        if (fileName[pos] != '-' || fileName[pos + 1] != 'r')
            return false;
        pos += 2;

        // Ревизия: ровно 20 десятичных цифр (без знака/пробелов).
        if (!long.TryParse(
                fileName.AsSpan(pos, RevisionLength), NumberStyles.None, CultureInfo.InvariantCulture,
                out revision))
            return false;
        pos += RevisionLength;

        if (fileName[pos] != '-' || fileName[pos + 1] != 's')
            return false;
        pos += 2;

        // SHA-256: ровно 64 hex, ТОЛЬКО нижний регистр (единственная форма канона).
        var hash = fileName.AsSpan(pos, HashLength);
        foreach (var c in hash)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
                return false;
        }

        pos += HashLength;
        if (!fileName.AsSpan(pos).SequenceEqual(StateSuffix.AsSpan()))
            return false;

        sha256Hex = hash.ToString();
        takenUnix = taken.ToUnixTimeSeconds();
        return true;
    }

    /// <summary>Разбор штампа снятия SnapshotJob
    /// snapshot-&lt;yyyyMMdd-HHmmss&gt;.db (локальный файл ДО переименования в
    /// каноническое имя); каноническое имя штампом не считается.</summary>
    public static bool TryParseJobFileStamp(string fileName, out long takenUnix)
    {
        takenUnix = 0;
        const string dbSuffix = ".db";
        if (fileName.Length != FilePrefixLength + StampLength + 3
            || !fileName.StartsWith(FilePrefix, StringComparison.Ordinal)
            || !fileName.EndsWith(dbSuffix, StringComparison.Ordinal))
            return false;
        if (!DateTimeOffset.TryParseExact(
                fileName.Substring(FilePrefixLength, StampLength), StampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var taken))
            return false;
        takenUnix = taken.ToUnixTimeSeconds();
        return true;
    }
}
