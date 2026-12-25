using DataCluster.Shared.Core;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;

namespace DataCluster.AdminPanel.Api.Inspection;

/// <summary>Ответ GET /api/etcd: состояние etcd + домен EtcdNode.</summary>
public sealed record EtcdDto(
    IReadOnlyList<EtcdEndpointDto> Endpoints,
    IReadOnlyList<EtcdMemberDto> Members,
    IReadOnlyList<EtcdAlarmDto> Alarms,
    bool QuorumSuspected,
    DateTimeOffset LastRefreshUtc,
    int? DeclaredNodes,
    long? CreatedUnix,
    IReadOnlyList<EtcdManagedNodeDto> Nodes,
    EtcdSnapshotExportDto? Snapshots);

public sealed record EtcdEndpointDto(
    string Url,
    bool Reachable,
    double? LatencyMs,
    string? Version,
    long? DbSizeBytes,
    string? LeaderMemberId,
    ulong? RaftTerm,
    IReadOnlyList<string> Errors,
    bool Active);

public sealed record EtcdMemberDto(
    string Id, string? Name, IReadOnlyList<string> PeerUrls, IReadOnlyList<string> ClientUrls, bool IsLeader);

public sealed record EtcdAlarmDto(string MemberId, string Type);

public sealed record EtcdManagedNodeDto(string NodeId, string? State, string? PlacedOn);

/// <summary>EtcdSnapshot → DTO: чистая функция.</summary>
public static class EtcdMapper
{
    public static EtcdDto Map(EtcdSnapshot snapshot)
    {
        var etcd = snapshot.EtcdStatus;
        var leaderId = etcd.Endpoints
            .FirstOrDefault(e => e.Reachable && e.LeaderMemberId is > 0)?.LeaderMemberId
            ?? etcd.Endpoints.FirstOrDefault(e => e.LeaderMemberId is > 0)?.LeaderMemberId;
        return new EtcdDto(
            [.. etcd.Endpoints.Select(e => new EtcdEndpointDto(
                e.Url, e.Reachable, e.LatencyMs, e.Version, e.DbSizeBytes,
                e.LeaderMemberId?.ToString(), e.RaftTerm, e.Errors, e.Url == etcd.ActiveEndpoint))],
            [.. etcd.Members.Select(m => new EtcdMemberDto(
                m.Id.ToString(), m.Name, m.PeerUrls, m.ClientUrls,
                leaderId is not null && m.Id == leaderId))],
            [.. etcd.Alarms.Select(a => new EtcdAlarmDto(
                a.MemberId.ToString(), EtcdAlarmRule.AlarmTypeName(a.Type)))],
            etcd.QuorumSuspected,
            etcd.LastRefreshUtc,
            snapshot.Domain?.DeclaredNodes,
            snapshot.Domain?.CreatedUnix,
            [.. (snapshot.Domain?.Nodes ?? []).Select(n => new EtcdManagedNodeDto(n.NodeId, n.State, n.PlacedOn))],
            OverviewMapper.MapExport(snapshot.SnapshotExport));
    }
}

/// <summary>Хендлер: store → отказ «снапшота нет» (503) или маппер.</summary>
public sealed class EtcdQueryHandler(ISnapshotStore store)
{
    public Result<EtcdDto> Handle()
    {
        var snapshot = store.Current;
        return snapshot is null
            ? Result<EtcdDto>.Failed(new SnapshotNotReadyException())
            : Result<EtcdDto>.Success(EtcdMapper.Map(snapshot));
    }
}
