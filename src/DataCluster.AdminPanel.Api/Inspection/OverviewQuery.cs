using DataCluster.Shared.Core;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;

namespace DataCluster.AdminPanel.Api.Inspection;

/// <summary>Ответ GET /api/overview: сводка etcd-контура, узлов и алертов.</summary>
public sealed record OverviewDto(
    int AlertsCritical,
    int AlertsWarning,
    OverviewEtcdDto Etcd,
    int? DeclaredNodes,
    int ManagedNodes,
    string? Leader,
    EtcdSnapshotExportDto? Snapshots,
    IReadOnlyList<OverviewWorkerDto> Workers,
    OverviewS3Dto S3,
    long SnapshotAgeMs,
    bool Stale,
    long IntervalSeconds);

public sealed record OverviewEtcdDto(bool Reachable, int EndpointsOk, int EndpointsTotal, bool QuorumSuspected);

public sealed record OverviewS3Dto(
    int ClustersTotal,
    int NodesRunning,
    int NodesTotal,
    int AlertsCritical,
    int AlertsWarning);

public sealed record OverviewWorkerDto(string Instance, string Url, string Health);

public sealed record EtcdSnapshotExportDto(
    string? State,
    long? LastUploadedUnix,
    string? LastObject,
    string? LastSha256,
    long? SizeBytes,
    int? IntervalMin,
    string? Error);

/// <summary>Снапшот → сводка: чистая функция.</summary>
public static class OverviewMapper
{
    public static OverviewDto Map(EtcdSnapshot snapshot, DateTimeOffset nowUtc, double refreshIntervalSeconds)
    {
        var age = nowUtc - snapshot.BuiltAtUtc;
        var leader = snapshot.EtcdStatus.Endpoints
            .FirstOrDefault(e => e.Reachable && e.LeaderMemberId is > 0)?.LeaderMemberId
            ?? snapshot.EtcdStatus.Endpoints.FirstOrDefault(e => e.LeaderMemberId is > 0)?.LeaderMemberId;
        var s3Alerts = snapshot.Alerts.Where(a =>
            a.Kind.StartsWith("s3-", StringComparison.Ordinal) || a.Target == "s3worker").ToArray();
        return new OverviewDto(
            snapshot.Alerts.Count(a => a.Severity == AlertSeverity.Critical),
            snapshot.Alerts.Count(a => a.Severity == AlertSeverity.Warning),
            new OverviewEtcdDto(
                snapshot.EtcdStatus.Reachable,
                snapshot.EtcdStatus.Endpoints.Count(e => e.Reachable),
                snapshot.EtcdStatus.Endpoints.Count,
                snapshot.EtcdStatus.QuorumSuspected),
            snapshot.Domain?.DeclaredNodes,
            snapshot.Domain?.Nodes.Count ?? 0,
            leader?.ToString(),
            MapExport(snapshot.SnapshotExport),
            [.. (snapshot.WorkerEndpoints ?? []).Select(e => new OverviewWorkerDto(
                e.InstanceId, e.Url,
                (snapshot.WorkerHealth?.FirstOrDefault(h => h.InstanceId == e.InstanceId)?.Status
                    ?? WorkerHealthStatus.Unreachable).ToString().ToLowerInvariant()))],
            new OverviewS3Dto(
                snapshot.S3Clusters.Count,
                snapshot.S3Clusters.Sum(c => c.Nodes.Count(n =>
                    string.Equals(n.State, "RUNNING", StringComparison.Ordinal))),
                snapshot.S3Clusters.Sum(c => c.Nodes.Count),
                s3Alerts.Count(a => a.Severity == AlertSeverity.Critical),
                s3Alerts.Count(a => a.Severity == AlertSeverity.Warning)),
            Math.Max(0L, (long)Math.Round(age.TotalMilliseconds)),
            age > TimeSpan.FromSeconds(SnapshotStaleRule.Multiplier * refreshIntervalSeconds),
            (long)Math.Round(refreshIntervalSeconds));
    }

    public static EtcdSnapshotExportDto? MapExport(EtcdSnapshotExportInfo? export)
        => export is null
            ? null
            : new EtcdSnapshotExportDto(
                export.State, export.LastUploadedUnix, export.LastObject,
                export.LastSha256, export.SizeBytes, export.IntervalMin, export.Error);
}

/// <summary>Хендлер: store → отказ «снапшота нет» (503) или маппер.</summary>
public sealed class OverviewQueryHandler(
    ISnapshotStore store,
    TimeProvider time,
    Microsoft.Extensions.Options.IOptions<EtcdOptions> options)
{
    public Result<OverviewDto> Handle()
    {
        var snapshot = store.Current;
        if (snapshot is null)
            return Result<OverviewDto>.Failed(new SnapshotNotReadyException());
        var interval = options.Value.RefreshIntervalSeconds > 0 ? options.Value.RefreshIntervalSeconds : 3;
        return Result<OverviewDto>.Success(OverviewMapper.Map(snapshot, time.GetUtcNow(), interval));
    }
}

/// <summary>Снапшот ещё не собран: API отвечает 503.</summary>
public sealed class SnapshotNotReadyException() : Exception("etcd snapshot has not been collected yet");
