using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.App;

public sealed record HeartbeatPayload(
    [property: JsonPropertyName("instance")] string Instance,
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("leader_claim")] bool LeaderClaim,
    [property: JsonPropertyName("unix")] long Unix);

// Координационная отметка воркера POST /api/s3worker/heartbeat
// (arch/etcdnode/07-api.md §2, spec.md §4.4): instance/address/leader_claim/unix,
// время берётся из TimeProvider; leader_claim=true только при подтверждённом лидерстве.
public static class HeartbeatLoop
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Result<HeartbeatPayload> Build(
        string instance, string address, bool leaderClaim, TimeProvider clock)
    {
        if (string.IsNullOrWhiteSpace(instance))
            return Result<HeartbeatPayload>.Failed(new ArgumentException("heartbeat instance is required"));
        if (!S3WorkerEnv.IsHttpsUrl(address))
            return Result<HeartbeatPayload>.Failed(
                new ArgumentException("heartbeat address must be an absolute https URL with host"));

        var unix = clock.GetUtcNow().ToUnixTimeSeconds();
        if (unix <= 0)
            return Result<HeartbeatPayload>.Failed(new ArgumentException("heartbeat unix must be positive"));

        return Result<HeartbeatPayload>.Success(new HeartbeatPayload(instance, address, leaderClaim, unix));
    }

    public static async ValueTask<Result<bool>> SendAsync(
        HttpClient http, string baseUrl, HeartbeatPayload payload, CancellationToken ct)
    {
        try
        {
            var body = JsonSerializer.Serialize(payload, JsonOptions);
            using var response = await http.PostAsync(
                $"{baseUrl.TrimEnd('/')}/api/s3worker/heartbeat",
                new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var status = (int)response.StatusCode;
            if (status == 400 || status == 503)
                return Result<bool>.Failed(new ApplicationException($"heartbeat rejected: {status}"));
            if (!response.IsSuccessStatusCode)
                return Result<bool>.Failed(new ApplicationException($"heartbeat unavailable: {status}"));

            var json = await response.Content.ReadAsStringAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("accepted", out var accepted)
                    && accepted.ValueKind == JsonValueKind.True)
                {
                    return Result<bool>.Success(true);
                }
            }
            catch (JsonException)
            {
                // Тело ответа в ошибку и логи не попадает.
            }

            return Result<bool>.Failed(
                new ApplicationException("heartbeat response is invalid JSON or not accepted"));
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Result<bool>.Failed(new ApplicationException("heartbeat request failed", e));
        }
    }
}
