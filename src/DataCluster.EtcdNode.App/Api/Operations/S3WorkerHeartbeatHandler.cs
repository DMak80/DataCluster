using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record S3WorkerHeartbeatResponse(
    [property: JsonPropertyName("accepted")] bool Accepted);

/// <summary>POST /api/s3worker/heartbeat (arch/etcdnode/07-api.md §2,
/// processes/j-worker-coordination.md §1–§2): валидация тела и запись отметки
/// обычным ключом без lease; 400 — S3WorkerValidationException, 503 — прочий
/// отказ etcd.</summary>
public sealed class S3WorkerHeartbeatHandler(
    WorkerCoordinationStore store, TimeProvider time)
{
    public async Task<Result<S3WorkerHeartbeatResponse>> HandleAsync(
        Stream body, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        }
        catch (JsonException)
        {
            return Result<S3WorkerHeartbeatResponse>.Failed(
                new S3WorkerValidationException("невалидный JSON тела heartbeat"));
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("instance", out var instanceProp) ||
                instanceProp.ValueKind != JsonValueKind.String ||
                instanceProp.GetString() is not { } instance ||
                string.IsNullOrWhiteSpace(instance) ||
                !root.TryGetProperty("address", out var addressProp) ||
                addressProp.ValueKind != JsonValueKind.String ||
                addressProp.GetString() is not { } address ||
                !Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(uri.Host) ||
                !root.TryGetProperty("leader_claim", out var claimProp) ||
                (claimProp.ValueKind != JsonValueKind.True && claimProp.ValueKind != JsonValueKind.False) ||
                !root.TryGetProperty("unix", out var unixProp) ||
                unixProp.ValueKind != JsonValueKind.Number ||
                !unixProp.TryGetInt64(out var unix) ||
                unix <= 0)
            {
                return Result<S3WorkerHeartbeatResponse>.Failed(
                    new S3WorkerValidationException("невалидное тело heartbeat"));
            }

            var updatedUnix = time.GetUtcNow().ToUnixTimeSeconds();
            var heartbeat = new WorkerHeartbeat(
                address, claimProp.ValueKind == JsonValueKind.True, unix, updatedUnix);
            var write = await store.WriteHeartbeatAsync(
                "s3worker", instance, heartbeat, EtcdDomainKeys.LocalEndpoint, ct);
            return write.IsSuccess
                ? Result<S3WorkerHeartbeatResponse>.Success(new S3WorkerHeartbeatResponse(true))
                : Result<S3WorkerHeartbeatResponse>.Failed(write.Error!);
        }
    }
}
