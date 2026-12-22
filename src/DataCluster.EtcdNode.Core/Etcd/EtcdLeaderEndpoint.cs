using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Клиентский URL лидера etcd для мутаций: member-RPC —
/// arch/etcdnode/05-membership.md §6, клиентские API-мутации —
/// arch/etcdnode/07-api.md §2 «Декларация состава»: LeaderMemberId из
/// /v3/maintenance/status (чтение локально, без аутентификации) → член
/// member list → его ClientUrls[0] (непустой). Клиент не знает, кто лидер,
/// и обращается к любому etcdNode — etcdNode адресует мутацию лидеру
/// напрямую. Лидер не определён/недоступен (нет LeaderMemberId, member list
/// не читается, член не найден, пустой client URL) — transient Failed, без
/// fallback на localhost.</summary>
public static class EtcdLeaderEndpoint
{
    /// <summary>Клиентский URL лидера из уже прочитанных фактов (member list +
    /// LeaderMemberId); null — лидер не определён.</summary>
    public static string? FromMembers(IReadOnlyList<EtcdMember> members, ulong? leaderMemberId)
    {
        if (leaderMemberId is not { } leaderId)
            return null;
        var leader = members.FirstOrDefault(m => m.Id == leaderId);
        return leader?.ClientUrls.FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
    }

    /// <summary>Свежие факты с localhost: status → LeaderMemberId → member list →
    /// клиентский URL лидера; ошибка чтения/неопределённость — Failed.</summary>
    public static async Task<Result<string>> ResolveAsync(
        IEtcdGateway gateway, IReadOnlyList<string> endpoints, CancellationToken ct)
    {
        EtcdStatusPayload? status = null;
        Exception? lastStatusError = null;
        foreach (var endpoint in endpoints)
        {
            var probe = await gateway.StatusAsync(endpoint, ct);
            if (probe.IsSuccess)
            {
                status = probe.Value;
                break;
            }

            lastStatusError = probe.Error;
        }

        if (status is null)
            return Result<string>.Failed(
                lastStatusError ?? new EtcdUnreachableException("etcd endpoints are not set"));
        if (status.LeaderMemberId is not { } leaderId)
            return Result<string>.Failed(new ApplicationException(
                "etcd has no leader — mutation is deferred to the next tick"));

        IReadOnlyList<EtcdMember>? members = null;
        Exception? lastMembersError = null;
        foreach (var endpoint in endpoints)
        {
            var list = await gateway.MemberListAsync(endpoint, ct);
            if (list.IsSuccess)
            {
                members = list.Value;
                break;
            }

            lastMembersError = list.Error;
        }

        if (members is null)
            return Result<string>.Failed(
                lastMembersError ?? new EtcdUnreachableException("etcd endpoints are not set"));
        var leader = members.FirstOrDefault(m => m.Id == leaderId);
        if (leader is null)
            return Result<string>.Failed(new ApplicationException(
                $"etcd leader member {leaderId} is absent from member list — mutation is deferred to the next tick"));
        var endpointUrl = leader.ClientUrls.FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
        if (endpointUrl is null)
            return Result<string>.Failed(new ApplicationException(
                $"etcd leader member {leaderId} has no client URL — mutation is deferred to the next tick"));
        return Result<string>.Success(endpointUrl);
    }
}
