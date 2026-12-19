using DataCluster.Shared.Core;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;

namespace DataCluster.AdminPanel.Api.Inspection;

/// <summary>Ответ GET /api/alerts: один алерт каталога.</summary>
public sealed record AlertDto(
    string Id,
    string Severity,
    string Kind,
    string Target,
    string Message,
    IReadOnlyDictionary<string, string>? Details,
    long? SinceUnix,
    string? Hint,
    string? Remedy,
    string? RemedyText);

/// <summary>Core → DTO и фильтры severity/kind: чистые функции.</summary>
public static class AlertsMapper
{
    public static IReadOnlyList<AlertDto> Map(IReadOnlyList<Alert> alerts)
        => [.. alerts.Select(ToDto)];

    public static AlertDto ToDto(Alert alert)
        => new(
            alert.Id,
            SeverityName(alert.Severity),
            alert.Kind,
            alert.Target,
            alert.Message,
            alert.Details,
            alert.SinceUnix,
            alert.Hint,
            RemedyName(alert.Remedy),
            alert.RemedyText);

    public static IReadOnlyList<Alert> ApplyFilters(
        IReadOnlyList<Alert> alerts, AlertSeverity? severity, string? kind)
        => [.. alerts
            .Where(a => severity is null || a.Severity == severity)
            .Where(a => kind is null || a.Kind == kind)];

    public static string SeverityName(AlertSeverity severity)
        => severity switch
        {
            AlertSeverity.Critical => "critical",
            AlertSeverity.Warning => "warning",
            _ => "info",
        };

    private static string RemedyName(AlertRemedy remedy)
        => remedy switch
        {
            AlertRemedy.WorkerAuto => "worker-auto",
            AlertRemedy.OperatorApi => "operator-api",
            _ => "operator-runbook",
        };
}

/// <summary>Хендлер: store → отказ «снапшота нет» (503) или фильтры+маппер.</summary>
public sealed class AlertsQueryHandler(ISnapshotStore store)
{
    public Result<IReadOnlyList<AlertDto>> Handle(AlertSeverity? severity, string? kind)
    {
        var snapshot = store.Current;
        return snapshot is null
            ? Result<IReadOnlyList<AlertDto>>.Failed(new SnapshotNotReadyException())
            : Result<IReadOnlyList<AlertDto>>.Success(AlertsMapper.Map(
                AlertsMapper.ApplyFilters(snapshot.Alerts, severity, kind)));
    }
}
