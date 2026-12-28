using System.Text.Json.Serialization;

namespace DataCluster.EtcdNode.Core.Workers;

// Исключение валидации тела запроса /api/s3worker/* (400 на границе API).
public sealed class S3WorkerValidationException(string message) : Exception(message);

// Домены настроек S3Worker и проверка границ ключей/префиксов
// (arch/etcdnode/00-etcd-contract.md §1–§2, 07-api.md §2).
public static class S3WorkerSettingsKeys
{
    public const string ClustersPrefix = "/s3/clusters/";
    public const string WorkerPrefix = "/s3worker/";
    public const string BucketKey = "/settings/s3worker/bucket";

    // Ключ ЗАПИСИ: внутри одного из доменов и с непустым хвостом после префикса.
    public static bool IsDomainKey(string? key)
        => key is not null && InDomain(key, out var prefix) && key.Length > prefix.Length;

    // Префикс ЧТЕНИЯ: внутри одного из доменов (корень допустим), либо точный
    // ключ /settings/s3worker/bucket, записанный EtcdNode для имени бакета.
    public static bool IsDomainPrefix(string? prefix)
        => prefix is not null
           && (InDomain(prefix, out _)
               || string.Equals(prefix, BucketKey, StringComparison.Ordinal));

    // Префикс УДАЛЕНИЯ: только внутри доменов воркера, /settings/** не затрагивается.
    public static bool IsDeletePrefix(string? prefix)
        => prefix is not null && InDomain(prefix, out _);

    // Строгий base64 без пробелов (07-api.md §2).
    public static bool IsValidBase64(string? value)
        => value is not null
           && value.All(c => !char.IsWhiteSpace(c))
           && Convert.TryFromBase64String(value, new byte[(value.Length * 3 + 3) / 4], out _);

    private static bool InDomain(string value, out string prefix)
    {
        if (value.StartsWith(ClustersPrefix, StringComparison.Ordinal))
        {
            prefix = ClustersPrefix;
            return true;
        }

        if (value.StartsWith(WorkerPrefix, StringComparison.Ordinal))
        {
            prefix = WorkerPrefix;
            return true;
        }

        prefix = string.Empty;
        return false;
    }
}

public sealed record S3WorkerSettingItem(string Key, string ValueB64);

public sealed record S3WorkerReadItem(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value_b64")] string ValueB64,
    [property: JsonPropertyName("mod_revision")] ulong ModRevision,
    [property: JsonPropertyName("version")] ulong Version);
