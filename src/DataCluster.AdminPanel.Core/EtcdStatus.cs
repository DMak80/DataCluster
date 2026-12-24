namespace DataCluster.AdminPanel.Core;

/// <summary>Состояние etcd-контура: endpoints, members, alarms, свежесть и счётчик отказов.</summary>
public sealed record EtcdStatus(
    bool Reachable,
    IReadOnlyList<EtcdEndpoint> Endpoints,
    IReadOnlyList<PanelMember> Members,
    IReadOnlyList<PanelAlarm> Alarms,
    string? ActiveEndpoint,
    bool QuorumSuspected,
    DateTimeOffset LastRefreshUtc,
    int ConsecutiveFailures);

/// <summary>Результат GET /api/admin-panel/cluster/maintenance (или ошибки транспорта).</summary>
public sealed record EtcdEndpoint(
    string Url,
    bool Reachable,
    double? LatencyMs,
    string? Version,
    long? DbSizeBytes,
    ulong? LeaderMemberId,
    ulong? RaftIndex,
    ulong? RaftTerm,
    IReadOnlyList<string> Errors);
