using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Core;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>Чтение данных панели через API агента EtcdNode (arch/adminpanel/02-etcd-contract.md §2–§3).</summary>
public sealed class AdminPanelDataGateway(IWorkerApiGateway gateway) : IAdminPanelDataGateway
{
    public Task<Result<KeysReadResult>> ReadKeysAsync(IReadOnlyList<string> prefixes, CancellationToken ct)
        => SendAsync(HttpMethod.Post, "/api/admin-panel/keys", new { prefixes }, AdminPanelApiParser.ParseKeys, ct);

    public Task<Result<IReadOnlyList<PanelMember>>> ReadMembersAsync(CancellationToken ct)
        => SendAsync(HttpMethod.Get, "/api/admin-panel/cluster/members", null, AdminPanelApiParser.ParseMembers, ct);

    public Task<Result<IReadOnlyList<PanelAlarm>>> ReadAlarmsAsync(CancellationToken ct)
        => SendAsync(HttpMethod.Get, "/api/admin-panel/cluster/alarms", null, AdminPanelApiParser.ParseAlarms, ct);

    public Task<Result<IReadOnlyList<MaintenanceMember>>> ReadMaintenanceAsync(CancellationToken ct)
        => SendAsync(HttpMethod.Get, "/api/admin-panel/cluster/maintenance", null,
            AdminPanelApiParser.ParseMaintenance, ct);

    private async Task<Result<T>> SendAsync<T>(
        HttpMethod method, string path, object? body, Func<string?, T?> parse, CancellationToken ct)
        where T : class
    {
        WorkerApiResult response;
        try
        {
            response = await gateway.SendAsync(method, path, body, requestedBy: null, ct);
        }
        catch (WorkerApiUnavailableException e)
        {
            return Result<T>.Failed(e);
        }

        if (response.StatusCode is < 200 or > 299)
            return Result<T>.Failed(new InvalidOperationException(
                $"EtcdNode API {method} {path} returned HTTP {response.StatusCode}"));

        var parsed = parse(response.Body);
        if (parsed is null)
            return Result<T>.Failed(new InvalidOperationException(
                $"EtcdNode API {method} {path} returned malformed response"));

        return Result<T>.Success(parsed);
    }
}
