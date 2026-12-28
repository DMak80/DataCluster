using System.Text.Json.Serialization;

namespace DataCluster.S3Worker.Core;

// Модели графа репликации, статусов наблюдения и заявок этапа 11
// (arch/s3-clusters/02-keys.md §1–§2, 03-observation-statuses.md §1–§2,
// arch/s3-clusters/08-coordination.md §1, arch/s3worker/07-api.md §1).
// Парсеры читают только известные поля; неизвестные поля игнорируются.

// Ребро графа репликации: [{"a":"<I1>","b":"<I2>"},…].
public sealed record LinkPair(
    [property: JsonPropertyName("a")] string A,
    [property: JsonPropertyName("b")] string B);

// Тело замены графа: {"links":[{"a":…,"b":…},…]}.
public sealed record LinksRequest(
    [property: JsonPropertyName("links")] IReadOnlyList<LinkPair>? Links);

// Агрегат активных ping-проб по настроенным линкам.
public sealed record ConnectivityStatus(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("checked_unix")] long CheckedUnix,
    [property: JsonPropertyName("links")]
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Links = null,
    [property: JsonPropertyName("probe_error")] string? ProbeError = null)
{
    public const string StateOk = "OK";
    public const string StateDegraded = "DEGRADED";
    public const string StateDown = "DOWN";
}

// Расхождение содержимого bucket для одной упорядоченной пары (Ordinal).
public sealed record SyncPairDiff(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("to")] string To,
    [property: JsonPropertyName("missing")] long Missing,
    [property: JsonPropertyName("extra")] long Extra,
    [property: JsonPropertyName("lag_bytes")] long? LagBytes = null,
    [property: JsonPropertyName("lag_objects")] long? LagObjects = null);

// Агрегат сверки содержимого по настроенным линкам.
public sealed record SyncStatus(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("checked_unix")] long CheckedUnix,
    [property: JsonPropertyName("pairs")] IReadOnlyList<SyncPairDiff>? Pairs = null,
    [property: JsonPropertyName("last_error")] string? LastError = null)
{
    public const string StateSynced = "SYNCED";
    public const string StateLagging = "LAGGING";
    public const string StateDiverged = "DIVERGED";
}

// Метка заявки внепланового зонда или ротации кредов.
public sealed record RequestStamp(
    [property: JsonPropertyName("requested_unix")] long RequestedUnix,
    [property: JsonPropertyName("requested_by")] string RequestedBy);
