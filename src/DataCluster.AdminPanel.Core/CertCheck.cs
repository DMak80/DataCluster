namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Результат read-only проверки серта (arch/adminpanel/03-panels.md §3):
/// валиден/нет, причина и признак серверного/собственного серта панели.
/// </summary>
public sealed record CertCheck(
    string Name,
    bool Valid,
    string? Reason,
    bool IsServer,
    bool IsOwn);
