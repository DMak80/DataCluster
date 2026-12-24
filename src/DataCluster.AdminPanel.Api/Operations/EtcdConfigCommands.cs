using System.Text.Json;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>Тело UI PUT /api/etcd/config: {"nodes":N}.</summary>
public sealed record PutEtcdConfigRequest(int Nodes);

/// <summary>Ответ 200 (зеркало тела агента {"nodes":N}).</summary>
public sealed record EtcdConfigPanelDto(int Nodes);

/// <summary>Невалидное N: панель дублирует UX-валидацию 0..7 до агента.</summary>
public sealed class InvalidNodesException(int nodes)
    : Exception($"nodes must be an integer in 0..7, got {nodes}");

/// <summary>
/// Прокси декларации состава (UI PUT /api/etcd/config: {"nodes":N}) в секцию
/// adminpanel API EtcdNode: панель не пишет в etcd; коды агента 400/409/503
/// проксируются 1:1.
/// </summary>
public sealed class EtcdConfigCommands(IWorkerApiGateway gateway)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Result<EtcdConfigPanelDto>> ApplyNodesAsync(int nodes, CancellationToken ct)
    {
        if (nodes is < 0 or > 7)
            return Result<EtcdConfigPanelDto>.Failed(new InvalidNodesException(nodes));

        WorkerApiResult response;
        try
        {
            response = await gateway.SendAsync(
                HttpMethod.Put, "/api/admin-panel/config", new { nodes }, requestedBy: null, ct);
        }
        catch (WorkerApiUnavailableException e)
        {
            return Result<EtcdConfigPanelDto>.Failed(e);
        }

        if (response.StatusCode is >= 200 and < 300)
        {
            var dto = string.IsNullOrWhiteSpace(response.Body)
                ? new EtcdConfigPanelDto(nodes)
                : JsonSerializer.Deserialize<EtcdConfigPanelDto>(response.Body, Json)
                  ?? new EtcdConfigPanelDto(nodes);
            return Result<EtcdConfigPanelDto>.Success(dto);
        }

        return Result<EtcdConfigPanelDto>.Failed(new WorkerProblemDetails(response.StatusCode, response.Body ?? ""));
    }
}
