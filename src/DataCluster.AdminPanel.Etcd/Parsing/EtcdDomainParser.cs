using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Parsing;

/// <summary>
/// Парсер домена /etcd/: config → декларация; /etcd/nodes/&lt;n&gt;/{state,placed_on}
/// (16 строчных hex) → managed-узлы; /etcd/nodes/used/&lt;name&gt; → реестр managed-имён.
/// Битые значения — parseError-записи, тик не падает.
/// </summary>
public static class EtcdDomainParser
{
    public static (EtcdDomainInfo? Domain, IReadOnlyList<KeyParseError> Errors) Parse(
        PanelKey? configKv, IReadOnlyList<PanelKey> nodeKvs)
    {
        var errors = new List<KeyParseError>();
        int? declared = null;
        long? created = null;
        if (configKv is { } cfg)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cfg.Value);
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    if (root.TryGetProperty("nodes", out var n)
                        && n.ValueKind == System.Text.Json.JsonValueKind.Number
                        && n.TryGetInt32(out var declaredNodes))
                        declared = declaredNodes;
                    if (root.TryGetProperty("created_unix", out var c)
                        && c.ValueKind == System.Text.Json.JsonValueKind.Number
                        && c.TryGetInt64(out var createdUnix))
                        created = createdUnix;
                }
                else
                {
                    errors.Add(new KeyParseError(cfg.Key, "config is not a JSON object"));
                }
            }
            catch (System.Text.Json.JsonException ex)
            {
                errors.Add(new KeyParseError(cfg.Key, $"broken /etcd/config JSON: {ex.Message}"));
            }
        }

        var nodes = new Dictionary<string, ManagedNodeView>(StringComparer.Ordinal);
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in nodeKvs)
        {
            var segments = kv.Key.Split('/');
            if (segments.Length != 5 || segments[1] != "etcd" || segments[2] != "nodes")
                continue;
            // Реестр managed-имён /etcd/nodes/used/<name>: добавляем до проверки 16-hex nodeId.
            if (segments[3] == "used")
            {
                if (!string.IsNullOrEmpty(segments[4]))
                    usedNames.Add(segments[4]);
                continue;
            }
            // <n> — ровно 16 строчных hex.
            var nodeId = segments[3];
            if (nodeId.Length != 16 || !nodeId.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
                continue;
            var value = string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value.Trim().Trim('"');
            switch (segments[4])
            {
                case "state":
                    nodes[nodeId] = new ManagedNodeView(nodeId, value,
                        nodes.TryGetValue(nodeId, out var byState) ? byState.PlacedOn : null);
                    break;
                case "placed_on":
                    nodes[nodeId] = new ManagedNodeView(nodeId,
                        nodes.TryGetValue(nodeId, out var byPlaced) ? byPlaced.State : null, value);
                    break;
            }
        }

        return (new EtcdDomainInfo(declared, created,
            nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal).ToList(), UsedNames: usedNames), errors);
    }
}
