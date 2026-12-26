using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>
/// Ответ канала 1 не соответствует контракту (503 панели без деталей тела и секретов).
/// Единственное объявление; выбрасывается парсером Channel1WorkerParser.
/// </summary>
public sealed class Channel1ResponseFormatException()
    : Exception("Channel 1 response does not match the contract");

/// <summary>Не-2xx ответ агента канала 1 (статус и тело ProblemDetails для проброса панелью).</summary>
public sealed class Channel1AgentException(int statusCode, string body)
    : Exception($"Channel 1 agent responded {statusCode}")
{
    public int StatusCode { get; } = statusCode;

    public string Body { get; } = body;
}

/// <summary>Клиент канала 1: 4 операции /api/admin-panel/workers/{type}* через IWorkerApiGateway.</summary>
public interface IChannel1WorkerClient
{
    Task<WorkerCountInfo> PutCountAsync(string type, long count, CancellationToken ct);

    Task<IReadOnlyList<WorkerAddressStatusItem>> GetWorkersAsync(string type, CancellationToken ct);

    Task<WorkerServerCertBatch> PostServerCertAsync(string type, CancellationToken ct);

    Task<WorkerServerCertBatch> GetServerCertAsync(string type, CancellationToken ct);
}

/// <summary>
/// Вызовы канала 1 по discovery с failover шлюза: не-2xx → Channel1AgentException,
/// сетевой сбой → WorkerApiUnavailableException, невалидное тело → Channel1ResponseFormatException.
/// Тела ответов и секреты в логи не пишутся.
/// </summary>
public sealed class Channel1WorkerClient(IWorkerApiGateway gateway) : IChannel1WorkerClient
{
    public async Task<WorkerCountInfo> PutCountAsync(string type, long count, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Put, WorkersPath(type) + "/count", new { count }, ct);
        return Channel1WorkerParser.ParseCount(response.Body);
    }

    public async Task<IReadOnlyList<WorkerAddressStatusItem>> GetWorkersAsync(string type, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Get, WorkersPath(type), null, ct);
        return Channel1WorkerParser.ParseWorkers(response.Body);
    }

    public async Task<WorkerServerCertBatch> PostServerCertAsync(string type, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Post, WorkersPath(type) + "/server-cert", null, ct);
        return Channel1WorkerParser.ParseServerCert(response.Body);
    }

    public async Task<WorkerServerCertBatch> GetServerCertAsync(string type, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Get, WorkersPath(type) + "/server-cert", null, ct);
        return Channel1WorkerParser.ParseServerCert(response.Body);
    }

    private async Task<WorkerApiResult> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var response = await gateway.SendAsync(method, path, body, requestedBy: null, ct);
        if (response.StatusCode is < 200 or > 299)
            throw new Channel1AgentException(response.StatusCode, response.Body ?? "");
        if (string.IsNullOrWhiteSpace(response.Body))
            throw new Channel1ResponseFormatException();
        return response;
    }

    private static string WorkersPath(string type)
        => "/api/admin-panel/workers/" + Uri.EscapeDataString(type);
}
