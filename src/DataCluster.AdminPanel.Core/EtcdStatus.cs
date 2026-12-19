using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.Core;

/// <summary>Состояние etcd-контура: endpoints, members, alarms, свежесть и счётчик отказов.</summary>
public sealed record EtcdStatus(
    bool Reachable,
    IReadOnlyList<EtcdEndpoint> Endpoints,
    IReadOnlyList<EtcdMember> Members,
    IReadOnlyList<EtcdAlarm> Alarms,
    string? ActiveEndpoint,
    bool QuorumSuspected,
    DateTimeOffset LastRefreshUtc,
    int ConsecutiveFailures);

/// <summary>Результат персонального /v3/maintenance/status (или ошибки транспорта).</summary>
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
