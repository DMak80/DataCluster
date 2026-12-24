namespace DataCluster.AdminPanel.Core;

/// <summary>Член etcd из GET /api/admin-panel/cluster/members.</summary>
public sealed record PanelMember(
    ulong Id,
    string? Name,
    IReadOnlyList<string> PeerUrls,
    IReadOnlyList<string> ClientUrls,
    bool IsLearner = false);

/// <summary>Тревога etcd из GET /api/admin-panel/cluster/alarms.</summary>
public sealed record PanelAlarm(ulong MemberId, PanelAlarmType Type);

public enum PanelAlarmType
{
    None = 0,
    NoSpace = 1,
    Corrupt = 2,
}
