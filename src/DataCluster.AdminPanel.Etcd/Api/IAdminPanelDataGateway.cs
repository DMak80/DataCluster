using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Core;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>Слой чтения данных панели через API секции /api/admin-panel/*.</summary>
public interface IAdminPanelDataGateway
{
    Task<Result<KeysReadResult>> ReadKeysAsync(IReadOnlyList<string> prefixes, CancellationToken ct);
    Task<Result<IReadOnlyList<PanelMember>>> ReadMembersAsync(CancellationToken ct);
    Task<Result<IReadOnlyList<PanelAlarm>>> ReadAlarmsAsync(CancellationToken ct);
    Task<Result<IReadOnlyList<MaintenanceMember>>> ReadMaintenanceAsync(CancellationToken ct);
}
