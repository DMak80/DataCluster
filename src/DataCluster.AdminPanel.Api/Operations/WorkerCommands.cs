using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using Microsoft.AspNetCore.Http;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>Ошибка API агента: статус + сырое тело ProblemDetails (проксируется как есть).</summary>
public sealed class WorkerProblemDetails(int statusCode, string body)
    : Exception($"worker API responded {statusCode}")
{
    public int StatusCode { get; } = statusCode;

    public string Body { get; } = body;
}

/// <summary>
/// Read-only эффективный конфиг EtcdNode через API (секция adminpanel,
/// failover по discovery); панель не вызывает старт/стоп узла.
/// </summary>
public sealed class WorkerCommands(
    IWorkerApiGateway gateway,
    IChannel1WorkerClient? channel1 = null,
    WorkerAddressSelector? selector = null)
{
    private readonly IChannel1WorkerClient _channel1 = channel1 ?? new Channel1WorkerClient(gateway);
    private readonly WorkerAddressSelector _selector = selector ?? new WorkerAddressSelector();

    /// <summary>On-demand GET /api/admin-panel/config живого агента (failover), тело отдаётся как есть.</summary>
    public async Task<Result<JsonElement>> EffectiveConfigAsync(CancellationToken ct)
    {
        WorkerApiResult response;
        try
        {
            response = await gateway.SendAsync(
                HttpMethod.Get, "/api/admin-panel/config", body: null, requestedBy: null, ct);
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

    /// <summary>PUT /api/workers/{type}/count → PUT /api/admin-panel/workers/{type}/count.</summary>
    public Task<Result<WorkerCountResponseDto>> PutCountAsync(string type, long count, CancellationToken ct)
        => CallAsync(async () =>
        {
            var info = await _channel1.PutCountAsync(type, count, ct);
            return new WorkerCountResponseDto(info.Type, info.Count);
        });

    /// <summary>GET /api/workers/{type} → GET /api/admin-panel/workers/{type}.</summary>
    public Task<Result<WorkerAddressesResponseDto>> GetWorkersAsync(string type, CancellationToken ct)
        => CallAsync(async () => ToDto(await _channel1.GetWorkersAsync(type, ct)));

    /// <summary>POST /api/workers/{type}/server-cert → POST /api/admin-panel/workers/{type}/server-cert.</summary>
    public Task<Result<WorkerServerCertResponseDto>> PostServerCertAsync(string type, CancellationToken ct)
    {
        if (!WorkerTypes.ServerCertTypes.Contains(type))
            return Task.FromResult(Result<WorkerServerCertResponseDto>.Failed(
                new WorkerProblemDetails(StatusCodes.Status404NotFound, "")));
        return CallAsync(async () => ToDto(await _channel1.PostServerCertAsync(type, ct)));
    }

    /// <summary>GET /api/workers/{type}/server-cert → GET /api/admin-panel/workers/{type}/server-cert.</summary>
    public Task<Result<WorkerServerCertResponseDto>> GetServerCertAsync(string type, CancellationToken ct)
    {
        if (!WorkerTypes.ServerCertTypes.Contains(type))
            return Task.FromResult(Result<WorkerServerCertResponseDto>.Failed(
                new WorkerProblemDetails(StatusCodes.Status404NotFound, "")));
        return CallAsync(async () => ToDto(await _channel1.GetServerCertAsync(type, ct)));
    }

    /// <summary>Отбор только ACTIVE-адресов из ответа канала 1 для канала 2.</summary>
    public Task<Result<ActiveWorkerAddressesResponseDto>> GetActiveAddressesAsync(string type, CancellationToken ct)
        => CallAsync(async () =>
        {
            var items = await _channel1.GetWorkersAsync(type, ct);
            var selected = _selector.Select(items);
            if (selected.Count == 0)
                throw new WorkerApiUnavailableException("no active worker addresses");
            return new ActiveWorkerAddressesResponseDto(
                selected
                    .Select(item => new ActiveWorkerAddressDto(item.Instance, item.Address))
                    .ToList());
        });

    private static async Task<Result<T>> CallAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return Result<T>.Success(await action());
        }
        catch (Channel1AgentException e)
        {
            return Result<T>.Failed(new WorkerProblemDetails(e.StatusCode, e.Body));
        }
        catch (Exception e) when (e is WorkerApiUnavailableException or Channel1ResponseFormatException)
        {
            return Result<T>.Failed(e);
        }
    }

    private static WorkerAddressesResponseDto ToDto(IReadOnlyList<WorkerAddressStatusItem> items)
        => new(items
            .OrderBy(item => item.Instance, StringComparer.Ordinal)
            .Select(item => new WorkerAddressStatusItemDto(
                item.Instance,
                item.Address,
                item.Status.ToString().ToUpperInvariant(),
                item.Leader,
                item.LastSeenUnix))
            .ToList());

    private static WorkerServerCertResponseDto ToDto(WorkerServerCertBatch batch)
        => new(batch.Type, batch.Generated, batch.Items
            .OrderBy(item => item.Instance, StringComparer.Ordinal)
            .Select(item => new WorkerServerCertItemDto(item.Instance, item.Generated, item.UpdatedUnix))
            .ToList());
}
