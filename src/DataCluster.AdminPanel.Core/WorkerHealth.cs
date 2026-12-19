namespace DataCluster.AdminPanel.Core;

/// <summary>Статус health-пробы инстанса агента EtcdNode.</summary>
public enum WorkerHealthStatus
{
    Healthy,
    Degraded,
    Unreachable,
}

/// <summary>Результат одной health-пробы инстанса агента.</summary>
public sealed record WorkerHealth(
    string InstanceId,
    string Url,
    WorkerHealthStatus Status,
    DateTimeOffset CheckedAtUtc,
    string? Detail);
