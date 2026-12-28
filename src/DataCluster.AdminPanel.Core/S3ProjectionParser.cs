using System.Text.Json;
using System.Text.RegularExpressions;

namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Толерантный разбор проекции /s3/clusters/** (arch/adminpanel/processes/p-s3-domain-projection.md):
/// читает только известные ключи и поля, изолирует секреты и PKI, не роняет тик на битом JSON.
/// </summary>
public static partial class S3ProjectionParser
{
    private const string Prefix = "/s3/clusters/";

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$")]
    private static partial Regex ClusterNameRegex();

    public static S3ProjectionResult Parse(IReadOnlyList<PanelKey> items)
    {
        var builders = new Dictionary<string, ClusterBuilder>(StringComparer.Ordinal);
        var errors = new List<KeyParseError>();
        var unknownKeys = 0;

        foreach (var item in items)
        {
            if (!item.Key.StartsWith(Prefix, StringComparison.Ordinal))
                continue;

            var rest = item.Key[Prefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0 || slash == rest.Length - 1 || !ClusterNameRegex().IsMatch(rest[..slash]))
            {
                unknownKeys++;
                continue;
            }

            var name = rest[..slash];
            var relative = rest[(slash + 1)..];
            if (IsIgnoredPki(relative))
                continue;

            if (!builders.TryGetValue(name, out var builder))
                builders[name] = builder = new ClusterBuilder(name);
            builder.Consume(Prefix + name + "/" + relative, relative, item.Value, errors, ref unknownKeys);
        }

        return new S3ProjectionResult(
            builders.Values.OrderBy(b => b.Name, StringComparer.Ordinal).Select(b => b.Build()).ToArray(),
            errors,
            unknownKeys);
    }

    private static bool IsIgnoredPki(string relative)
    {
        if (relative == "pki" || relative.StartsWith("pki/", StringComparison.Ordinal))
            return true;
        if (!relative.StartsWith("nodes/", StringComparison.Ordinal))
            return false;
        var parts = relative.Split('/');
        return parts.Length >= 3 && parts[2] == "pki";
    }

    private static JsonDocument? ParseDocument(string key, string value, string section, List<KeyParseError> errors)
    {
        try
        {
            return JsonDocument.Parse(value);
        }
        catch (JsonException)
        {
            // Причина без фрагмента значения: в Value могут быть секреты.
            errors.Add(new KeyParseError(key, $"invalid JSON in {section}"));
            return null;
        }
    }

    private static JsonDocument? ParseObject(string key, string value, string section, List<KeyParseError> errors)
    {
        var doc = ParseDocument(key, value, section, errors);
        if (doc is null)
            return null;
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new KeyParseError(key, $"unexpected JSON type in {section}"));
            doc.Dispose();
            return null;
        }
        return doc;
    }

    private static JsonDocument? ParseArray(string key, string value, string section, List<KeyParseError> errors)
    {
        var doc = ParseDocument(key, value, section, errors);
        if (doc is null)
            return null;
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new KeyParseError(key, $"unexpected JSON type in {section}"));
            doc.Dispose();
            return null;
        }
        return doc;
    }

    private static string? Str(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static long? Num64(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var value)
            ? value
            : null;

    private static int? Num32(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var value)
            ? value
            : null;

    private sealed class ClusterBuilder(string name)
    {
        public string Name { get; } = name;
        public string State { get; private set; } = "ACTIVE";
        public string Platform { get; private set; } = string.Empty;
        public int NodesDeclared { get; private set; }
        public bool EtcdBackup { get; private set; }
        public long CreatedUnix { get; private set; }
        public string? RootUser { get; private set; }
        public List<S3AccessKeyMeta> AccessKeys { get; } = [];
        public string? Endpoints { get; private set; }
        public List<S3ReplicationLink> Links { get; } = [];
        public List<string> Denylist { get; } = [];
        public S3ConnectivityInfo? Connectivity { get; private set; }
        public S3SyncInfo? Sync { get; private set; }
        public Dictionary<string, NodeBuilder> Nodes { get; } = new(StringComparer.Ordinal);
        public int UnknownKeys { get; private set; }

        public void Consume(
            string key, string relative, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            switch (relative)
            {
                case "config":
                    ReadConfig(key, value, errors, ref unknownKeys);
                    break;
                case "secrets":
                    ReadSecrets(key, value, errors);
                    break;
                case "endpoints":
                    Endpoints = value;
                    break;
                case "links":
                    ReadLinks(key, value, errors, ref unknownKeys);
                    break;
                case "denylist":
                    ReadDenylist(key, value, errors, ref unknownKeys);
                    break;
                case "connectivity":
                    ReadConnectivity(key, value, errors, ref unknownKeys);
                    break;
                case "sync":
                    ReadSync(key, value, errors, ref unknownKeys);
                    break;
                default:
                    if (relative.StartsWith("nodes/", StringComparison.Ordinal))
                        ReadNodeKey(key, relative, value, errors, ref unknownKeys);
                    else
                        CountUnknown(ref unknownKeys);
                    break;
            }
        }

        public S3ClusterInfo Build()
        {
            var denylist = Denylist.ToArray();
            var denied = new HashSet<string>(denylist, StringComparer.Ordinal);
            var nodes = Nodes.Values
                .OrderBy(n => n.Name, StringComparer.Ordinal)
                .Select(n => n.Build(denied.Contains(n.Name)))
                .ToArray();
            return new S3ClusterInfo(
                Name, State, Platform, NodesDeclared, EtcdBackup, RootUser, AccessKeys.ToArray(),
                CreatedUnix, Endpoints, nodes, Links.ToArray(), denylist, Connectivity, Sync, UnknownKeys);
        }

        private void CountUnknown(ref int totalUnknown)
        {
            UnknownKeys++;
            totalUnknown++;
        }

        private void CountUnknownFields(JsonElement obj, string[] known, ref int totalUnknown)
        {
            foreach (var prop in obj.EnumerateObject())
                if (!known.Contains(prop.Name, StringComparer.Ordinal))
                    CountUnknown(ref totalUnknown);
        }

        private void ReadConfig(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseObject(key, value, "config", errors);
            if (doc is null)
                return;
            var root = doc.RootElement;
            CountUnknownFields(root, ["platform", "nodes", "etcd_backup", "created_unix", "state"], ref unknownKeys);
            Platform = Str(root, "platform") ?? string.Empty;
            NodesDeclared = Num32(root, "nodes") ?? 0;
            EtcdBackup = root.TryGetProperty("etcd_backup", out var backup) && backup.ValueKind == JsonValueKind.True;
            CreatedUnix = Num64(root, "created_unix") ?? 0;
            State = Str(root, "state") is { Length: > 0 } state ? state : "ACTIVE";
        }

        private void ReadSecrets(string key, string value, List<KeyParseError> errors)
        {
            using var doc = ParseObject(key, value, "secrets", errors);
            if (doc is null)
                return;
            // Из секретов извлекаются только root_user и access_keys[].{name,policy};
            // все прочие поля (включая секретные) не сохраняются и не учитываются в unknownKeys.
            var root = doc.RootElement;
            RootUser = Str(root, "root_user");
            if (!root.TryGetProperty("access_keys", out var keys) || keys.ValueKind != JsonValueKind.Array)
                return;
            foreach (var entry in keys.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;
                var entryName = Str(entry, "name");
                var policy = Str(entry, "policy");
                if (entryName is not null && policy is not null)
                    AccessKeys.Add(new S3AccessKeyMeta(entryName, policy));
            }
        }

        private void ReadLinks(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseArray(key, value, "links", errors);
            if (doc is null)
                return;
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;
                CountUnknownFields(entry, ["a", "b"], ref unknownKeys);
                var a = Str(entry, "a");
                var b = Str(entry, "b");
                if (a is not null && b is not null)
                    Links.Add(new S3ReplicationLink(a, b));
            }
        }

        private void ReadDenylist(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseArray(key, value, "denylist", errors);
            if (doc is null)
                return;
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String)
                    Denylist.Add(entry.GetString() ?? string.Empty);
                else
                    CountUnknown(ref unknownKeys);
            }
        }

        private void ReadConnectivity(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseObject(key, value, "connectivity", errors);
            if (doc is null)
                return;
            var root = doc.RootElement;
            CountUnknownFields(root, ["state", "checked_unix", "links", "probe_error"], ref unknownKeys);
            var links = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            if (root.TryGetProperty("links", out var matrix) && matrix.ValueKind == JsonValueKind.Object)
            {
                foreach (var row in matrix.EnumerateObject())
                {
                    if (row.Value.ValueKind != JsonValueKind.Object)
                        continue;
                    var peers = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var peer in row.Value.EnumerateObject())
                        if (peer.Value.ValueKind == JsonValueKind.String)
                            peers[peer.Name] = peer.Value.GetString() ?? string.Empty;
                    links[row.Name] = peers;
                }
            }
            Connectivity = new S3ConnectivityInfo(
                Str(root, "state") ?? string.Empty,
                Num64(root, "checked_unix") ?? 0,
                links,
                Str(root, "probe_error"));
        }

        private void ReadSync(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseObject(key, value, "sync", errors);
            if (doc is null)
                return;
            var root = doc.RootElement;
            CountUnknownFields(root, ["state", "checked_unix", "pairs", "last_error"], ref unknownKeys);
            var pairs = new List<S3SyncPair>();
            if (root.TryGetProperty("pairs", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in items.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                        continue;
                    CountUnknownFields(entry, ["from", "to", "missing", "extra", "lag_bytes", "lag_objects"], ref unknownKeys);
                    var from = Str(entry, "from");
                    var to = Str(entry, "to");
                    if (from is not null && to is not null)
                    {
                        pairs.Add(new S3SyncPair(
                            from, to,
                            Num64(entry, "missing") ?? 0,
                            Num64(entry, "extra") ?? 0,
                            Num64(entry, "lag_bytes"),
                            Num64(entry, "lag_objects")));
                    }
                }
            }
            Sync = new S3SyncInfo(
                Str(root, "state") ?? string.Empty,
                Num64(root, "checked_unix") ?? 0,
                pairs,
                Str(root, "last_error"));
        }

        private void ReadNodeKey(
            string key, string relative, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            var parts = relative.Split('/');
            if (parts.Length < 3 || parts[1].Length == 0)
            {
                CountUnknown(ref unknownKeys);
                return;
            }
            if (!Nodes.TryGetValue(parts[1], out var node))
                Nodes[parts[1]] = node = new NodeBuilder(parts[1]);

            switch (parts[2])
            {
                case "state":
                    node.State = value.Trim();
                    break;
                case "placed_on":
                    node.PlacedOn = value.Trim();
                    break;
                case "placement":
                    node.Placement = ReadPlacement(key, value, errors, ref unknownKeys);
                    break;
                case "resources":
                    node.Resources = ReadResources(key, value, errors, ref unknownKeys);
                    break;
                case "usage":
                    node.Usage = ReadUsage(key, value, errors, ref unknownKeys);
                    break;
                default:
                    CountUnknown(ref unknownKeys);
                    break;
            }
        }

        private S3Placement? ReadPlacement(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseObject(key, value, "placement", errors);
            if (doc is null)
                return null;
            var root = doc.RootElement;
            CountUnknownFields(root, ["docker_host", "swarm_node", "swarm_labels"], ref unknownKeys);
            Dictionary<string, string>? labels = null;
            if (root.TryGetProperty("swarm_labels", out var labelsElement) && labelsElement.ValueKind == JsonValueKind.Object)
            {
                labels = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var prop in labelsElement.EnumerateObject())
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        labels[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
            return new S3Placement(Str(root, "docker_host"), Str(root, "swarm_node"), labels);
        }

        private S3Resources? ReadResources(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseObject(key, value, "resources", errors);
            if (doc is null)
                return null;
            var root = doc.RootElement;
            CountUnknownFields(root, ["cpu", "mem", "disk"], ref unknownKeys);
            return new S3Resources(Str(root, "cpu"), Str(root, "mem"), Str(root, "disk"));
        }

        private S3Usage? ReadUsage(string key, string value, List<KeyParseError> errors, ref int unknownKeys)
        {
            using var doc = ParseObject(key, value, "usage", errors);
            if (doc is null)
                return null;
            var root = doc.RootElement;
            CountUnknownFields(root, ["used_bytes", "total_bytes", "updated_unix"], ref unknownKeys);
            return new S3Usage(
                Num64(root, "used_bytes") ?? 0,
                Num64(root, "total_bytes") ?? 0,
                Num64(root, "updated_unix") ?? 0);
        }
    }

    private sealed class NodeBuilder(string name)
    {
        public string Name { get; } = name;
        public string State { get; set; } = "NOT_INITIALIZED";
        public string? PlacedOn { get; set; }
        public S3Placement? Placement { get; set; }
        public S3Resources? Resources { get; set; }
        public S3Usage? Usage { get; set; }

        public S3NodeInfo Build(bool denied)
            => new(Name, State, PlacedOn, Placement, Resources, Usage, denied);
    }
}
