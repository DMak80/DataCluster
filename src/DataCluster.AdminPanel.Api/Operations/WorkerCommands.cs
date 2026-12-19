using System.Text.Json;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>Ошибка API агента: статус + сырое тело ProblemDetails (проксируется как есть).</summary>
public sealed class WorkerProblemDetails(int statusCode, string body)
    : Exception($"worker API responded {statusCode}")
{
    public int StatusCode { get; } = statusCode;

    public string Body { get; } = body;
}

/// <summary>
/// Три канонических действия панели через API EtcdNode: рестарт конкретного
/// агента и read-only эффективный конфиг. Панель в etcd не пишет.
/// </summary>
public sealed class WorkerCommands(IWorkerApiGateway gateway)
{
    /// <summary>Рестарт выбранного агента без failover; нет instance — 503.</summary>
    public async Task<Result<WorkerApiResult>> RestartAsync(
        string instanceId, string? requestedBy, CancellationToken ct)
    {
        try
        {
            var response = await gateway.SendToAsync(
                instanceId, HttpMethod.Post, "/api/restart", body: null, requestedBy, ct);
            return response.StatusCode is >= 200 and < 300
                ? Result<WorkerApiResult>.Success(response)
                : Result<WorkerApiResult>.Failed(new WorkerProblemDetails(response.StatusCode, response.Body ?? ""));
        }
        catch (WorkerApiUnavailableException e)
        {
            return Result<WorkerApiResult>.Failed(e);
        }
    }

    /// <summary>On-demand GET /api/config живого агента (failover), тело отдаётся как есть.</summary>
    public async Task<Result<JsonElement>> EffectiveConfigAsync(CancellationToken ct)
    {
        WorkerApiResult response;
        try
        {
            response = await gateway.SendAsync(
                HttpMethod.Get, "/api/config", body: null, requestedBy: null, ct);
        }
        catch (WorkerApiUnavailableException e)
        {
            return Result<JsonElement>.Failed(e);
        }

        if (response.StatusCode is >= 200 and < 300)
        {
            if (string.IsNullOrWhiteSpace(response.Body))
                return Result<JsonElement>.Failed(new WorkerApiUnavailableException("empty effective config"));
            return Result<JsonElement>.Success(
                JsonSerializer.Deserialize<JsonElement>(response.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }

        return Result<JsonElement>.Failed(new WorkerProblemDetails(response.StatusCode, response.Body ?? ""));
    }
}
