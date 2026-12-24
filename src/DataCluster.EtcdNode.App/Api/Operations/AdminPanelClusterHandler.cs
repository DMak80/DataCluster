using System.Globalization;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api.Operations;

// Ответы GET /api/admin-panel/cluster/* (arch/etcdnode/07-api.md §2
// «Тела операций»): имена полей фиксированы каноном.
public sealed record AdminPanelMembersResponse(
    [property: JsonPropertyName("members")] IReadOnlyList<AdminPanelMemberItem> Members);

public sealed record AdminPanelMemberItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("peer_urls")] IReadOnlyList<string> PeerUrls,
    [property: JsonPropertyName("client_urls")] IReadOnlyList<string> ClientUrls,
    [property: JsonPropertyName("is_learner")] bool IsLearner);

public sealed record AdminPanelAlarmsResponse(
    [property: JsonPropertyName("alarms")] IReadOnlyList<AdminPanelAlarmItem> Alarms);

public sealed record AdminPanelAlarmItem(
    [property: JsonPropertyName("member_id")] string MemberId,
    [property: JsonPropertyName("alarm")] string Alarm);

public sealed record AdminPanelMaintenanceResponse(
    [property: JsonPropertyName("members")] IReadOnlyList<AdminPanelMaintenanceMemberItem> Members);

public sealed record AdminPanelMaintenanceMemberItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("endpoint")] string Endpoint,
    [property: JsonPropertyName("reachable")] bool Reachable,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("db_size")] long DbSize,
    [property: JsonPropertyName("leader")] bool Leader,
    [property: JsonPropertyName("raft_term")] ulong RaftTerm,
    [property: JsonPropertyName("errors")] IReadOnlyList<string> Errors);

/// <summary>Кластерные метаданные секции панели (07-api.md §2):
/// members/alarms/maintenance читают локальный etcd через gateway агента
/// с кредами; maintenance опрашивает статус каждого члена по
/// http://&lt;имя&gt;:2379 анонимным maintenance/status (10-etcd-auth.md §2).
/// Ошибка member list/alarms — Failed (503 в ApiModule); отказ статуса
/// отдельного члена — reachable=false в успешном ответе 200.</summary>
public sealed class AdminPanelClusterHandler(IEtcdGateway gateway)
{
    public async Task<Result<AdminPanelMembersResponse>> MembersAsync(CancellationToken ct)
    {
        var list = await gateway.MemberListAsync(EtcdDomainKeys.LocalEndpoint, ct);
        if (!list.IsSuccess)
            return Result<AdminPanelMembersResponse>.Failed(list.Error!);
        var members = list.Value
            .OrderBy(m => m.Id)
            .Select(m => new AdminPanelMemberItem(
                Hex(m.Id),
                m.Name ?? string.Empty,
                m.PeerUrls,
                m.ClientUrls,
                m.IsLearner))
            .ToList();
        return Result<AdminPanelMembersResponse>.Success(new AdminPanelMembersResponse(members));
    }

    public async Task<Result<AdminPanelAlarmsResponse>> AlarmsAsync(CancellationToken ct)
    {
        var alarms = await gateway.AlarmAsync(EtcdDomainKeys.LocalEndpoint, ct);
        if (!alarms.IsSuccess)
            return Result<AdminPanelAlarmsResponse>.Failed(alarms.Error!);
        var items = alarms.Value
            .OrderBy(a => a.MemberId)
            .ThenBy(a => (int)a.Type)
            .Select(a => new AdminPanelAlarmItem(
                Hex(a.MemberId),
                a.Type.ToString().ToUpperInvariant()))
            .ToList();
        return Result<AdminPanelAlarmsResponse>.Success(new AdminPanelAlarmsResponse(items));
    }

    public async Task<Result<AdminPanelMaintenanceResponse>> MaintenanceAsync(CancellationToken ct)
    {
        var list = await gateway.MemberListAsync(EtcdDomainKeys.LocalEndpoint, ct);
        if (!list.IsSuccess)
            return Result<AdminPanelMaintenanceResponse>.Failed(list.Error!);

        var members = new List<AdminPanelMaintenanceMemberItem>();
        foreach (var member in list.Value.OrderBy(m => m.Id))
        {
            var endpoint = string.IsNullOrWhiteSpace(member.Name)
                ? string.Empty
                : $"http://{member.Name}:2379";
            if (endpoint.Length == 0)
            {
                members.Add(new AdminPanelMaintenanceMemberItem(
                    Hex(member.Id), endpoint, false, string.Empty, 0, false, 0,
                    ["member name is empty"]));
                continue;
            }

            var status = await gateway.StatusAsync(endpoint, ct);
            if (!status.IsSuccess)
            {
                members.Add(new AdminPanelMaintenanceMemberItem(
                    Hex(member.Id), endpoint, false, string.Empty, 0, false, 0,
                    [status.Error?.Message ?? "status unavailable"]));
                continue;
            }

            var payload = status.Value;
            members.Add(new AdminPanelMaintenanceMemberItem(
                Hex(member.Id),
                endpoint,
                true,
                payload.Version ?? string.Empty,
                payload.DbSizeBytes ?? 0,
                payload.LeaderMemberId is { } leader && leader == member.Id,
                payload.RaftTerm ?? 0,
                []));
        }

        return Result<AdminPanelMaintenanceResponse>.Success(new AdminPanelMaintenanceResponse(members));
    }

    private static string Hex(ulong id) => id.ToString("x", CultureInfo.InvariantCulture);
}
