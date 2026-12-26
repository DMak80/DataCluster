using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Координационная отметка воркера
/// {"address","leader_claim","unix","updated_unix"} (arch/etcdnode/00-etcd-contract.md §1):
/// unix — время отметки (давность и last_seen_unix), updated_unix — время записи.</summary>
public sealed record WorkerHeartbeat(
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("leader_claim")] bool LeaderClaim,
    [property: JsonPropertyName("unix")] long Unix,
    [property: JsonPropertyName("updated_unix")] long UpdatedUnix)
{
    public static WorkerHeartbeat? TryParse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            if (!root.TryGetProperty("address", out var addressProp) ||
                addressProp.ValueKind != JsonValueKind.String ||
                addressProp.GetString() is not { } address ||
                !Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(uri.Host))
                return null;

            if (!root.TryGetProperty("leader_claim", out var claimProp) ||
                (claimProp.ValueKind != JsonValueKind.True && claimProp.ValueKind != JsonValueKind.False))
                return null;

            if (!root.TryGetProperty("unix", out var unixProp) ||
                unixProp.ValueKind != JsonValueKind.Number ||
                !unixProp.TryGetInt64(out var unix) ||
                unix <= 0)
                return null;

            if (!root.TryGetProperty("updated_unix", out var updatedProp) ||
                updatedProp.ValueKind != JsonValueKind.Number ||
                !updatedProp.TryGetInt64(out var updated) ||
                updated <= 0)
                return null;

            return new WorkerHeartbeat(address, claimProp.ValueKind == JsonValueKind.True, unix, updated);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this);
}
