using System.Globalization;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>
/// Разбор ответов секции /api/admin-panel/* (arch/etcdnode/07-api.md §2).
/// На ответ не по контракту возвращает null, не бросая исключений наружу.
/// </summary>
public static class AdminPanelApiParser
{
    public static KeysReadResult? ParseKeys(string? body)
    {
        using var doc = TryRoot(body);
        if (doc is null)
            return null;
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return null;

        var parsed = new List<PanelKey>();
        var errors = new List<KeyParseError>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return null;
            if (!item.TryGetProperty("key", out var keyEl) || !TryString(keyEl, out var key) || key.Length == 0)
                return null;

            var hasValue = item.TryGetProperty("value_b64", out var valueEl);
            var hasError = item.TryGetProperty("error", out var errorEl);
            if (hasValue && hasError)
                return null;
            if (hasValue)
            {
                if (!TryString(valueEl, out var b64))
                    return null;
                string value;
                try
                {
                    value = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                }
                catch (FormatException)
                {
                    return null;
                }

                if (!TryRevision(item, "mod_revision", out var modRevision)
                    || !TryRevision(item, "version", out var version))
                    return null;
                parsed.Add(new PanelKey(key, value, modRevision, version));
            }
            else if (hasError)
            {
                if (!TryString(errorEl, out var error))
                    return null;
                errors.Add(new KeyParseError(key, $"redacted value unavailable: {error}"));
            }
            else
            {
                return null;
            }
        }

        return new KeysReadResult(parsed, errors);
    }

    public static IReadOnlyList<PanelMember>? ParseMembers(string? body)
    {
        using var doc = TryRoot(body);
        if (doc is null)
            return null;
        if (!doc.RootElement.TryGetProperty("members", out var members) || members.ValueKind != JsonValueKind.Array)
            return null;

        var result = new List<PanelMember>();
        foreach (var item in members.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return null;
            if (!item.TryGetProperty("id", out var idEl) || !TryId(idEl, out var id))
                return null;
            if (!item.TryGetProperty("name", out var nameEl) || !TryString(nameEl, out var name))
                return null;
            if (!item.TryGetProperty("peer_urls", out var peerEl) || !TryUrls(peerEl, out var peerUrls))
                return null;
            if (!item.TryGetProperty("client_urls", out var clientEl) || !TryUrls(clientEl, out var clientUrls))
                return null;
            if (!item.TryGetProperty("is_learner", out var learnerEl) || !TryBool(learnerEl, out var isLearner))
                return null;

            result.Add(new PanelMember(id, name.Length == 0 ? null : name, peerUrls, clientUrls, isLearner));
        }

        return result;
    }

    public static IReadOnlyList<PanelAlarm>? ParseAlarms(string? body)
    {
        using var doc = TryRoot(body);
        if (doc is null)
            return null;
        if (!doc.RootElement.TryGetProperty("alarms", out var alarms) || alarms.ValueKind != JsonValueKind.Array)
            return null;

        var result = new List<PanelAlarm>();
        foreach (var item in alarms.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return null;
            if (!item.TryGetProperty("member_id", out var idEl) || !TryId(idEl, out var memberId))
                return null;
            if (!item.TryGetProperty("alarm", out var alarmEl) || !TryString(alarmEl, out var alarm))
                return null;

            PanelAlarmType? type = alarm switch
            {
                "NONE" => PanelAlarmType.None,
                "NOSPACE" => PanelAlarmType.NoSpace,
                "CORRUPT" => PanelAlarmType.Corrupt,
                _ => null,
            };
            if (type is null)
                return null;
            result.Add(new PanelAlarm(memberId, type.Value));
        }

        return result;
    }

    public static IReadOnlyList<MaintenanceMember>? ParseMaintenance(string? body)
    {
        using var doc = TryRoot(body);
        if (doc is null)
            return null;
        if (!doc.RootElement.TryGetProperty("members", out var members) || members.ValueKind != JsonValueKind.Array)
            return null;

        var result = new List<MaintenanceMember>();
        foreach (var item in members.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return null;
            if (!item.TryGetProperty("id", out var idEl) || !TryId(idEl, out var id))
                return null;
            if (!item.TryGetProperty("endpoint", out var endpointEl) || !TryString(endpointEl, out var endpoint))
                return null;
            if (!item.TryGetProperty("reachable", out var reachableEl) || !TryBool(reachableEl, out var reachable))
                return null;
            if (!item.TryGetProperty("version", out var versionEl) || !TryString(versionEl, out var version))
                return null;
            if (!item.TryGetProperty("db_size", out var dbEl) || dbEl.ValueKind != JsonValueKind.Number
                || !dbEl.TryGetInt64(out var dbSize))
                return null;
            if (!item.TryGetProperty("leader", out var leaderEl) || !TryBool(leaderEl, out var leader))
                return null;
            if (!item.TryGetProperty("raft_term", out var termEl) || termEl.ValueKind != JsonValueKind.Number
                || !termEl.TryGetUInt64(out var raftTerm))
                return null;
            if (!item.TryGetProperty("errors", out var errorsEl) || !TryUrls(errorsEl, out var errors))
                return null;

            result.Add(new MaintenanceMember(
                id, endpoint, reachable, version, dbSize, leader, raftTerm, errors));
        }

        return result;
    }

    private static JsonDocument? TryRoot(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return doc;
            doc.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryId(JsonElement element, out ulong id)
    {
        id = 0;
        return element.ValueKind == JsonValueKind.String
            && element.GetString() is { Length: > 0 } text
            && ulong.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out id);
    }

    private static bool TryString(JsonElement element, out string value)
    {
        value = "";
        if (element.ValueKind != JsonValueKind.String)
            return false;
        value = element.GetString() ?? "";
        return true;
    }

    private static bool TryBool(JsonElement element, out bool value)
    {
        value = false;
        if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;
        value = element.GetBoolean();
        return true;
    }

    private static bool TryUrls(JsonElement element, out IReadOnlyList<string> urls)
    {
        urls = [];
        if (element.ValueKind != JsonValueKind.Array)
            return false;
        var list = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (!TryString(item, out var value))
                return false;
            list.Add(value);
        }

        urls = list;
        return true;
    }

    private static bool TryRevision(JsonElement item, string name, out ulong revision)
    {
        revision = 0;
        if (!item.TryGetProperty(name, out var element))
            return true;
        return element.ValueKind == JsonValueKind.Number && element.TryGetUInt64(out revision);
    }
}
