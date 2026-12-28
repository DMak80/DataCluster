using System.Text.Json;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Типизированный слой поверх трёх операций канала 3 (SettingsClient):
// каноническая сериализация, проекция домена, чтение mod_revision для RMW
// и удаление по точным префиксам. Прямого etcd-клиента нет.
public sealed class SettingsRepository
{
    private static readonly string[] DomainPrefixes = [SettingsClient.ClustersPrefix, SettingsClient.WorkerPrefix];
    private static readonly string[] WorkerKinds =
        ["portalloc", "work", "claims", "rotations", "probes"];

    private readonly HttpClient _http;
    private readonly IReadOnlyList<string> _baseUrls;

    public SettingsRepository(HttpClient http, string baseUrl)
        : this(http, [baseUrl])
    {
    }

    public SettingsRepository(HttpClient http, IReadOnlyList<string> baseUrls)
    {
        if (baseUrls.Count == 0)
            throw new ArgumentException("settings repository requires at least one EtcdNode URL", nameof(baseUrls));
        _http = http;
        _baseUrls = baseUrls;
    }

    public ValueTask<Result<int>> WriteBatchAsync(
        IReadOnlyList<(string Key, string Value)> items, CancellationToken ct)
        => CallAsync(baseUrl => SettingsClient.WriteBatchAsync(_http, baseUrl, items, ct), ct);

    // Скалярные ключи домена (endpoints, nodes/<I>/state, nodes/<I>/placed_on)
    // пишутся plain-строками без JSON-квотирования; структурные значения —
    // каноническим JSON (arch/s3-clusters/02-keys.md §1–§2).
    public ValueTask<Result<int>> WriteObjectsAsync(
        IReadOnlyList<(string Key, object? Value)> items, CancellationToken ct)
        => WriteBatchAsync(
            items.Select(item => (item.Key, item.Value is string plain
                ? plain
                : DomainJson.Canonical(item.Value))).ToArray(), ct);

    public ValueTask<Result<int>> DeleteAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct)
        => CallAsync(baseUrl => SettingsClient.DeleteAsync(_http, baseUrl, prefixes, ct), ct);

    public async ValueTask<Result<IReadOnlyDictionary<string, SettingsReadItem>>> ReadRawAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        var result = await CallAsync(
            baseUrl => SettingsClient.ReadAsync(_http, baseUrl, prefixes, ct), ct);
        if (!result.IsSuccess)
            return Result<IReadOnlyDictionary<string, SettingsReadItem>>.Failed(result.Error!);

        var dict = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal);
        foreach (var item in result.Value)
            dict[item.Key] = item;
        return Result<IReadOnlyDictionary<string, SettingsReadItem>>.Success(dict);
    }

    // Чтение всех доменов /s3/clusters/ и /s3worker/ одним запросом (опросный кэш тика).
    public async ValueTask<Result<IReadOnlyDictionary<string, ClusterDomainState>>> ReadDomainAsync(
        CancellationToken ct)
    {
        var raw = await ReadRawAsync(DomainPrefixes, ct);
        if (!raw.IsSuccess)
            return Result<IReadOnlyDictionary<string, ClusterDomainState>>.Failed(raw.Error!);

        var clusters = new SortedDictionary<string, (string Cluster, Dictionary<string, SettingsReadItem> Items)>(
            StringComparer.Ordinal);
        foreach (var (key, item) in raw.Value)
        {
            if (!key.StartsWith(SettingsClient.ClustersPrefix, StringComparison.Ordinal))
                continue;
            var rest = key[SettingsClient.ClustersPrefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0 || !DomainValidation.IsValidName(rest[..slash]))
                continue;
            var cluster = rest[..slash];
            if (!clusters.TryGetValue(cluster, out var bucket))
            {
                bucket = (cluster, new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal));
                clusters[cluster] = bucket;
            }
            bucket.Items[key] = item;
        }

        foreach (var (key, item) in raw.Value)
        {
            if (!key.StartsWith(SettingsClient.WorkerPrefix, StringComparison.Ordinal))
                continue;
            foreach (var cluster in clusters.Keys)
            {
                if (IsWorkerKeyForCluster(key, cluster))
                    clusters[cluster].Items[key] = item;
            }
        }

        return Result<IReadOnlyDictionary<string, ClusterDomainState>>.Success(
            clusters.Values.ToDictionary(
                bucket => bucket.Cluster,
                bucket => BuildDomainState(bucket.Cluster, bucket.Items),
                StringComparer.Ordinal));
    }

    public async ValueTask<Result<ClusterDomainState>> ReadDomainAsync(string cluster, CancellationToken ct)
    {
        var domains = await ReadDomainAsync(ct);
        if (!domains.IsSuccess)
            return Result<ClusterDomainState>.Failed(domains.Error!);
        return Result<ClusterDomainState>.Success(
            domains.Value.TryGetValue(cluster, out var state)
                ? state
                : new ClusterDomainState { Cluster = cluster });
    }

    // Все ключи /s3/clusters/<C>/config вместе с Version/ModRevision — для клэйм-проверки
    // version(config)==0 и единственности etcd_backup=true (arch/s3worker/07-api.md §1/§3).
    public async ValueTask<Result<IReadOnlyDictionary<string, SettingsReadItem>>> ReadConfigsAsync(
        CancellationToken ct)
    {
        var raw = await ReadRawAsync([SettingsClient.ClustersPrefix], ct);
        if (!raw.IsSuccess)
            return Result<IReadOnlyDictionary<string, SettingsReadItem>>.Failed(raw.Error!);
        return Result<IReadOnlyDictionary<string, SettingsReadItem>>.Success(
            raw.Value.Where(kv => kv.Key.EndsWith("/config", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
    }

    public async ValueTask<Result<SettingsReadItem?>> ReadModRevisionAsync(string key, CancellationToken ct)
    {
        var raw = await ReadRawAsync([key], ct);
        if (!raw.IsSuccess)
            return Result<SettingsReadItem?>.Failed(raw.Error!);
        return Result<SettingsReadItem?>.Success(raw.Value.TryGetValue(key, out var item) ? item : null);
    }

    // Проекция сырых ключей канала 3 в типизированное состояние домена.
    // Неизвестные ключи собираются в UnknownKeys; битый JSON фиксируется в *Error
    // и не прерывает чтение остальных ключей (arch/s3-clusters/02-keys.md §3).
    public static ClusterDomainState BuildDomainState(
        string cluster, IReadOnlyDictionary<string, SettingsReadItem> raw)
    {
        var prefix = $"/s3/clusters/{cluster}/";
        var items = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var nodes = new Dictionary<string, NodeMutable>(StringComparer.Ordinal);

        SettingsReadItem? configItem = null, secretsItem = null, endpointsItem = null;
        ClusterConfig? config = null;
        ClusterSecrets? secrets = null;
        ClusterCaMaterial? pkiCa = null;
        ClusterIssuedPki? pkiOrchestrator = null;
        string? endpoints = null, configError = null, secretsError = null, endpointsError = null;
        string? pkiCaError = null, pkiOrchestratorError = null;
        IReadOnlyList<LinkPair>? links = null;
        string? linksError = null;
        IReadOnlyList<string>? denylist = null;
        string? denylistError = null;
        ConnectivityStatus? connectivity = null;
        string? connectivityError = null;
        SyncStatus? sync = null;
        string? syncError = null;
        RequestStamp? probeRequest = null, rotationRequest = null;

        foreach (var (key, item) in raw)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                items[key] = item;
                var suffix = key[prefix.Length..];
                if (suffix.StartsWith("nodes/", StringComparison.Ordinal))
                {
                    var parts = suffix.Split('/');
                    if (parts.Length == 3 && DomainValidation.IsValidName(parts[1]))
                    {
                        if (!nodes.TryGetValue(parts[1], out var node))
                            nodes[parts[1]] = node = new NodeMutable();
                        ApplyNodeField(node, parts[2], item);
                    }
                    else
                    {
                        unknown.Add(key);
                    }
                }
                else
                {
                    switch (suffix)
                    {
                        case "config":
                            configItem = item;
                            var parsedConfig = DecodeAndParse(item, DomainValidation.TryParseConfig);
                            config = parsedConfig.Value;
                            configError = parsedConfig.Error;
                            break;
                        case "secrets":
                            secretsItem = item;
                            var parsedSecrets = DecodeAndParse(item, DomainValidation.TryParseSecrets);
                            secrets = parsedSecrets.Value;
                            secretsError = parsedSecrets.Error;
                            break;
                        case "endpoints":
                            endpointsItem = item;
                            var parsedEndpoints = DecodeAndParse(item, DomainValidation.TryParseString);
                            endpoints = parsedEndpoints.Value;
                            endpointsError = parsedEndpoints.Error;
                            break;
                        case "links":
                            var parsedLinks = DecodeAndParse(item, DomainValidation.TryParseLinks);
                            links = parsedLinks.Value;
                            linksError = parsedLinks.Error;
                            break;
                        case "denylist":
                            var parsedDenylist = DecodeAndParse(item, DomainValidation.TryParseDenylist);
                            denylist = parsedDenylist.Value;
                            denylistError = parsedDenylist.Error;
                            break;
                        case "connectivity":
                            var parsedConnectivity = DecodeAndParse(item, DomainValidation.TryParseConnectivity);
                            connectivity = parsedConnectivity.Value;
                            connectivityError = parsedConnectivity.Error;
                            break;
                        case "sync":
                            var parsedSync = DecodeAndParse(item, DomainValidation.TryParseSyncStatus);
                            sync = parsedSync.Value;
                            syncError = parsedSync.Error;
                            break;
                        case "pki/ca":
                            var parsedCa = DecodeAndParse(item, DomainValidation.TryParseCa);
                            pkiCa = parsedCa.Value;
                            pkiCaError = parsedCa.Error;
                            break;
                        case "pki/orchestrator":
                            var parsedOrchestrator = DecodeAndParse(item, DomainValidation.TryParseIssuedPki);
                            pkiOrchestrator = parsedOrchestrator.Value;
                            pkiOrchestratorError = parsedOrchestrator.Error;
                            break;
                        default:
                            unknown.Add(key);
                            break;
                    }
                }
            }
            else if (IsWorkerKeyForCluster(key, cluster))
            {
                items[key] = item;
                if (string.Equals(key, $"/s3worker/probes/{cluster}", StringComparison.Ordinal))
                    (probeRequest, _) = DecodeAndParse(item, DomainValidation.TryParseRequestStamp);
                else if (string.Equals(key, $"/s3worker/rotations/{cluster}", StringComparison.Ordinal))
                    (rotationRequest, _) = DecodeAndParse(item, DomainValidation.TryParseRequestStamp);
            }
        }

        return new ClusterDomainState
        {
            Cluster = cluster,
            ConfigItem = configItem,
            Config = config,
            ConfigError = configError,
            SecretsItem = secretsItem,
            Secrets = secrets,
            SecretsError = secretsError,
            PkiCa = pkiCa,
            PkiCaError = pkiCaError,
            PkiOrchestrator = pkiOrchestrator,
            PkiOrchestratorError = pkiOrchestratorError,
            EndpointsItem = endpointsItem,
            Endpoints = endpoints,
            EndpointsError = endpointsError,
            Links = links,
            LinksError = linksError,
            Denylist = denylist,
            DenylistError = denylistError,
            Connectivity = connectivity,
            ConnectivityError = connectivityError,
            Sync = sync,
            SyncError = syncError,
            ProbeRequest = probeRequest,
            RotationRequest = rotationRequest,
            Nodes = nodes.ToDictionary(
                kv => kv.Key,
                kv => new NodeDomainState
                {
                    PlacementItem = kv.Value.PlacementItem,
                    Placement = kv.Value.Placement,
                    PlacementError = kv.Value.PlacementError,
                    ResourcesItem = kv.Value.ResourcesItem,
                    Resources = kv.Value.Resources,
                    ResourcesError = kv.Value.ResourcesError,
                    StateItem = kv.Value.StateItem,
                    State = kv.Value.State,
                    StateError = kv.Value.StateError,
                    PlacedOnItem = kv.Value.PlacedOnItem,
                    PlacedOn = kv.Value.PlacedOn,
                    PlacedOnError = kv.Value.PlacedOnError,
                    UsageItem = kv.Value.UsageItem,
                    Usage = kv.Value.Usage,
                    UsageError = kv.Value.UsageError,
                    PkiItem = kv.Value.PkiItem,
                    Pki = kv.Value.Pki,
                    PkiError = kv.Value.PkiError,
                    PkiIssued = kv.Value.PkiIssued,
                    PkiIssuedError = kv.Value.PkiIssuedError,
                },
                StringComparer.Ordinal),
            Items = items,
            UnknownKeys = unknown,
        };
    }

    private static bool IsWorkerKeyForCluster(string key, string cluster)
    {
        if (!key.StartsWith(SettingsClient.WorkerPrefix, StringComparison.Ordinal))
            return false;
        var rest = key[SettingsClient.WorkerPrefix.Length..];
        foreach (var kind in WorkerKinds)
        {
            var prefix = $"{kind}/{cluster}";
            if (rest.Length == prefix.Length && string.Equals(rest, prefix, StringComparison.Ordinal))
                return true;
            if (rest.Length > prefix.Length && rest.StartsWith(prefix, StringComparison.Ordinal)
                && rest[prefix.Length] == '/')
                return true;
        }
        return false;
    }

    private static (T? Value, string? Error) DecodeAndParse<T>(
        SettingsReadItem item, Func<string, Result<T>> parse)
    {
        string json;
        try
        {
            json = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException)
        {
            return (default, "value_b64 is invalid");
        }

        var parsed = parse(json);
        return parsed.IsSuccess ? (parsed.Value, null) : (default, parsed.Error!.Message);
    }

    // nodes/<I>/pki — JSON-объект (arch/s3-clusters/02-keys.md §1); семантика полей сертификата — этап 10.
    // Нечитаемое значение не попадает в Pki и фиксируется в PkiError.
    private static (string? Json, string? Error) DecodeAndValidatePki(SettingsReadItem item)
    {
        string json;
        try
        {
            json = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException)
        {
            return (null, "value_b64 is invalid");
        }

        var parsed = DomainJson.TryParse<JsonElement>(json);
        if (!parsed.IsSuccess)
            return (null, parsed.Error!.Message);

        // Значение может быть JSON-объектом либо экранированной JSON-строкой
        // с объектом (arch/s3-clusters/02-keys.md §2); семантика полей — этап 10.
        var element = parsed.Value;
        if (element.ValueKind == JsonValueKind.String)
        {
            var inner = element.GetString();
            if (inner is null)
                return (null, "pki JSON is not an object");
            var nested = DomainJson.TryParse<JsonElement>(inner);
            if (!nested.IsSuccess || nested.Value.ValueKind != JsonValueKind.Object)
                return (null, "pki JSON is not an object");
        }
        else if (element.ValueKind != JsonValueKind.Object)
        {
            return (null, "pki JSON is not an object");
        }

        return (json, null);
    }

    private static void ApplyNodeField(NodeMutable node, string field, SettingsReadItem item)
    {
        switch (field)
        {
            case "placement":
                node.PlacementItem = item;
                (node.Placement, node.PlacementError) = DecodeAndParse(item, DomainValidation.TryParsePlacement);
                break;
            case "resources":
                node.ResourcesItem = item;
                (node.Resources, node.ResourcesError) = DecodeAndParse(item, DomainValidation.TryParseResources);
                break;
            case "state":
                node.StateItem = item;
                (node.State, node.StateError) = DecodeAndParse(item, DomainValidation.TryParseString);
                break;
            case "placed_on":
                node.PlacedOnItem = item;
                (node.PlacedOn, node.PlacedOnError) = DecodeAndParse(item, DomainValidation.TryParseString);
                break;
            case "usage":
                node.UsageItem = item;
                (node.Usage, node.UsageError) = DecodeAndParse(item, DomainValidation.TryParseUsage);
                break;
            case "pki":
                node.PkiItem = item;
                (node.Pki, node.PkiError) = DecodeAndValidatePki(item);
                (node.PkiIssued, node.PkiIssuedError) =
                    DecodeAndParse(item, DomainValidation.TryParseIssuedPki);
                break;
        }
    }

    private async ValueTask<Result<T>> CallAsync<T>(
        Func<string, ValueTask<Result<T>>> call, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var baseUrl in _baseUrls)
        {
            var result = await call(baseUrl.TrimEnd('/'));
            if (result.IsSuccess)
                return result;
            last = result.Error;
        }
        return Result<T>.Failed(new ApplicationException("settings channel unavailable", last));
    }

    private sealed class NodeMutable
    {
        public SettingsReadItem? PlacementItem { get; set; }
        public PlacementSelector? Placement { get; set; }
        public string? PlacementError { get; set; }
        public SettingsReadItem? ResourcesItem { get; set; }
        public NodeResources? Resources { get; set; }
        public string? ResourcesError { get; set; }
        public SettingsReadItem? StateItem { get; set; }
        public string? State { get; set; }
        public string? StateError { get; set; }
        public SettingsReadItem? PlacedOnItem { get; set; }
        public string? PlacedOn { get; set; }
        public string? PlacedOnError { get; set; }
        public SettingsReadItem? UsageItem { get; set; }
        public NodeUsage? Usage { get; set; }
        public string? UsageError { get; set; }
        public SettingsReadItem? PkiItem { get; set; }
        public string? Pki { get; set; }
        public string? PkiError { get; set; }
        public ClusterIssuedPki? PkiIssued { get; set; }
        public string? PkiIssuedError { get; set; }
    }
}
