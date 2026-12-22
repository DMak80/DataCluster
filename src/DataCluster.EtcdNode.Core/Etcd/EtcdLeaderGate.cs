using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Гейт лидерства EtcdNode (arch/etcdnode/08-operability.md §1):
/// клейм /etcd/leader берёт и удерживает только агент, у которого локальный
/// etcd — лидер etcd-кластера. Локальное лидерство — /v3/maintenance/status
/// (localhost, без аутентификации) → LeaderMemberId равен ID своего члена
/// (member list с localhost, член по имени InstanceId). Не подтверждено
/// (лидер другой/не известен, свой член не найден, локальный etcd не
/// читается) — клейм не берётся, а удерживаемый освобождается
/// (ReleaseLeaderAsync), лидерские тики прерываются гвардом.</summary>
public sealed class EtcdLeaderGate(
    IEtcdGateway etcd,
    ClaimStore claims,
    ILogger<EtcdLeaderGate>? logger = null)
{
    /// <summary>Локальный etcd — лидер etcd-кластера? false — не лидер/не
    /// подтверждён; Failed — локальный etcd или member list не читаются.</summary>
    public async Task<Result<bool>> IsLocalEtcdLeaderAsync(CancellationToken ct)
    {
        var status = await etcd.StatusAsync(EtcdDomainKeys.LocalEndpoint, ct);
        if (!status.IsSuccess)
            return Result<bool>.Failed(status.Error!);
        if (status.Value.LeaderMemberId is not { } leaderId)
            return Result<bool>.Success(false);

        var members = await etcd.MemberListAsync(EtcdDomainKeys.LocalEndpoint, ct);
        if (!members.IsSuccess)
            return Result<bool>.Failed(members.Error!);
        var self = members.Value.FirstOrDefault(m =>
            string.Equals(m.Name, claims.InstanceId, StringComparison.Ordinal));
        return Result<bool>.Success(self is not null && self.Id == leaderId);
    }

    /// <summary>Перед лидерскими фазами цикла: подтвердить локальное лидерство
    /// etcd; не подтверждено — освободить удерживаемый клейм; подтверждено и
    /// клейма нет — попытаться взять. true — клейм наш и локальный etcd
    /// подтверждён лидером etcd-кластера.</summary>
    public async Task<Result<bool>> ReconcileLeadershipAsync(CancellationToken ct)
    {
        var local = await IsLocalEtcdLeaderAsync(ct);
        if (!local.IsSuccess)
        {
            if (claims.IsLeader)
            {
                await claims.ReleaseLeaderAsync(ct);
                logger?.LogWarning(
                    "etcdnode leadership released: local etcd is unavailable ({Message})",
                    local.Error?.Message);
            }

            return local;
        }

        if (!local.Value)
        {
            if (claims.IsLeader)
            {
                await claims.ReleaseLeaderAsync(ct);
                logger?.LogInformation("etcdnode leadership released: local etcd is not the leader");
            }

            return Result<bool>.Success(false);
        }

        if (claims.IsLeader)
            return Result<bool>.Success(true);

        var became = await claims.TryBecomeLeaderAsync(ct);
        if (became.IsSuccess && became.Value)
            logger?.LogInformation("etcdnode leadership acquired: {InstanceId}", claims.InstanceId);
        return became;
    }
}
