namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>Ответ API агента: статус + сырое тело (ProblemDetails проксируется как есть).</summary>
public sealed record WorkerApiResult(int StatusCode, string? Body);

/// <summary>
/// Нет живых endpoints последнего списка discovery, конкретного instance или
/// агент отверг mTLS (401/403) — 503-ветка панели, не 401 её cookie-сессии.
/// </summary>
public sealed class WorkerApiUnavailableException(string instance)
    : Exception($"EtcdNode API unavailable: {instance}");

/// <summary>HTTP-клиент панели к API агентов EtcdNode (только etcdnode).</summary>
public interface IWorkerApiGateway
{
    /// <summary>Failover по живым endpoint'ам; любой HTTP-ответ — результат.</summary>
    Task<WorkerApiResult> SendAsync(
        HttpMethod method, string path, object? body, string? requestedBy, CancellationToken ct);

    /// <summary>Адресация конкретному агенту без failover; нет instance — 503.</summary>
    Task<WorkerApiResult> SendToAsync(
        string instanceId, HttpMethod method, string path, object? body, string? requestedBy, CancellationToken ct);
}
