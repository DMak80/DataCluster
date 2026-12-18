using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Итог bootstrap-процесса seed'а (arch/etcdnode/processes/d-seed-lifecycle.md §0).</summary>
public enum SeedBootstrapOutcome
{
    /// <summary>Seed — единственный член: отсутствующие ключи записаны.</summary>
    Written,

    /// <summary>В member list есть другие члены: НИЧЕГО не пишется, штатная
    /// остановка (GRACEFUL_STOP).</summary>
    OtherMembersPresent,
}

public sealed record SeedBootstrapResult(SeedBootstrapOutcome Outcome, int WrittenKeys);

/// <summary>Bootstrap-запись конфигурации seed'ом ДО автомата вывода
/// (d-seed-lifecycle §0): ETCD_STARTING → MEMBER_CHECK → BOOTSTRAP_WRITE.
/// Member check строго до любых записей; запись — только ОТСУТСТВУЮЩИХ
/// ключей /settings/** (SettingsStore), /workers/api_tls/etcdnode и
/// /etcd/config (гард version==0). Существующие ключи не перезаписываются;
/// частичный успех допустим. Конфигурация seed'а — только env (значения
/// готовит вызывающий, App).</summary>
public sealed class SeedBootstrapProcess(
    IEtcdGateway gateway,
    string endpoint,
    IReadOnlyDictionary<string, string> settings,
    string? apiCertJson,
    int? declaredNodes,
    long createdUnix,
    DataCluster.EtcdNode.Core.Docker.Drivers.IContainerSelfStop? selfStop = null,
    string? nodeName = null,
    DataCluster.Shared.Core.Hosting.ILoopProgress? progress = null)
{
    public async Task<Result<SeedBootstrapResult>> ExecuteAsync(CancellationToken ct)
    {
        progress?.Mark();

        // MEMBER_CHECK: другие члены в member list — ничего не пишем.
        var members = await gateway.MemberListAsync(endpoint, ct);
        if (!members.IsSuccess)
            return Result<SeedBootstrapResult>.Failed(members.Error!);
        var seedMember = SeedLifecycleRules.FindSeed(members.Value);
        var others = members.Value.Any(m => !ReferenceEquals(m, seedMember));
        if (others)
        {
            // GRACEFUL_STOP: штатная остановка, НИЧЕГО не писать. Self-stop
            // идемпотентен; неудача — не блокирует (повтор — supervisord'ом
            // не нужен: контейнер остановит вызывающий контур/панель).
            if (selfStop is { } stop && nodeName is { Length: > 0 } name)
                await stop.StopSelfAsync(name, ct);
            return Result<SeedBootstrapResult>.Success(new SeedBootstrapResult(SeedBootstrapOutcome.OtherMembersPresent, 0));
        }

        progress?.Mark();

        // BOOTSTRAP_WRITE: /settings/** — только отсутствующие ключи.
        var written = await SettingsStore.WriteMissingAsync(gateway, endpoint, settings, ct);
        if (!written.IsSuccess)
            return Result<SeedBootstrapResult>.Failed(written.Error!);

        // Серт API: ключа нет — запись (существующий не перезаписывается).
        if (apiCertJson is { Length: > 0 } certJson)
        {
            var certTxn = await gateway.TxnAsync(
                endpoint,
                TxnRequest.Of(
                    [TxnCompare.NotExists(EtcdDomainKeys.CertKey)],
                    [new TxnOp.Put(EtcdDomainKeys.CertKey, certJson, null)]),
                ct);
            if (!certTxn.IsSuccess)
                return Result<SeedBootstrapResult>.Failed(certTxn.Error!);
        }

        // Декларация /etcd/config: единственная запись, гард version == 0.
        if (declaredNodes is { } nodes)
        {
            var cfgTxn = await gateway.TxnAsync(
                endpoint,
                TxnRequest.Of(
                    [TxnCompare.NotExists(EtcdDomainKeys.ConfigKey)],
                    [new TxnOp.Put(EtcdDomainKeys.ConfigKey, EtcdConfigJson.Serialize(nodes, createdUnix), null)]),
                ct);
            if (!cfgTxn.IsSuccess)
                return Result<SeedBootstrapResult>.Failed(cfgTxn.Error!);
        }

        progress?.Mark();
        return Result<SeedBootstrapResult>.Success(new SeedBootstrapResult(SeedBootstrapOutcome.Written, written.Value));
    }
}
