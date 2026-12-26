using System.Text.Json;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>
/// Строгий парсер ответов канала 1 (arch/etcdnode/07-api.md §2): читает только
/// whitelisted поля, игнорирует неизвестные, сортирует по instance (Ordinal),
/// при любом нарушении контракта бросает Channel1ResponseFormatException.
/// Тела ответов и секреты в сообщения об ошибках не попадают.
/// </summary>
public static class Channel1WorkerParser
{
    public static WorkerCountInfo ParseCount(string? body)
    {
        using var root = ParseRoot(body);
        var type = ReadString(root.RootElement, "type");
        var count = ReadInt64(root.RootElement, "count");
        if (count < 0)
            throw new Channel1ResponseFormatException();
        return new WorkerCountInfo(type, count);
    }

    public static IReadOnlyList<WorkerAddressStatusItem> ParseWorkers(string? body)
    {
        using var root = ParseRoot(body);
        if (!root.RootElement.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
            throw new Channel1ResponseFormatException();

        var result = new List<WorkerAddressStatusItem>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new Channel1ResponseFormatException();
            var instance = ReadString(item, "instance");
            var address = ReadHttpsAddress(item, "address");
            var status = ReadStatus(item, "status");
            var leader = ReadBool(item, "leader");
            var lastSeenUnix = ReadInt64(item, "last_seen_unix");
            result.Add(new WorkerAddressStatusItem(instance, address, status, leader, lastSeenUnix));
        }

        result.Sort((left, right) => StringComparer.Ordinal.Compare(left.Instance, right.Instance));
        return result;
    }

    public static WorkerServerCertBatch ParseServerCert(string? body)
    {
        using var root = ParseRoot(body);
        var type = ReadString(root.RootElement, "type");
        var generated = ReadBool(root.RootElement, "generated");
        if (!root.RootElement.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
            throw new Channel1ResponseFormatException();

        var result = new List<WorkerServerCertItem>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new Channel1ResponseFormatException();
            var instance = ReadString(item, "instance");
            var itemGenerated = ReadBool(item, "generated");
            long? updatedUnix = null;
            if (item.TryGetProperty("updated_unix", out var updated)
                && updated.ValueKind != JsonValueKind.Null)
            {
                if (updated.ValueKind != JsonValueKind.Number || !updated.TryGetInt64(out var unix))
                    throw new Channel1ResponseFormatException();
                updatedUnix = unix;
            }

            if (itemGenerated && updatedUnix is null)
                throw new Channel1ResponseFormatException();

            result.Add(new WorkerServerCertItem(instance, itemGenerated, updatedUnix));
        }

        result.Sort((left, right) => StringComparer.Ordinal.Compare(left.Instance, right.Instance));
        return new WorkerServerCertBatch(type, generated, result);
    }

    private static JsonDocument ParseRoot(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            throw new Channel1ResponseFormatException();
        try
        {
            var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return doc;
            doc.Dispose();
        }
        catch (JsonException)
        {
            // невалидный JSON — единый тип ошибки контракта
        }

        throw new Channel1ResponseFormatException();
    }

    private static string ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String
            || value.GetString() is not { Length: > 0 } text)
            throw new Channel1ResponseFormatException();
        return text;
    }

    private static long ReadInt64(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out var number))
            throw new Channel1ResponseFormatException();
        return number;
    }

    private static bool ReadBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new Channel1ResponseFormatException();
        return value.GetBoolean();
    }

    private static string ReadHttpsAddress(JsonElement element, string name)
    {
        var address = ReadString(element, name);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host))
            throw new Channel1ResponseFormatException();
        return address;
    }

    private static WorkerAddressStatus ReadStatus(JsonElement element, string name)
        => ReadString(element, name) switch
        {
            "ACTIVE" => WorkerAddressStatus.Active,
            "STALE" => WorkerAddressStatus.Stale,
            "UNREACHABLE" => WorkerAddressStatus.Unreachable,
            _ => throw new Channel1ResponseFormatException(),
        };
}
