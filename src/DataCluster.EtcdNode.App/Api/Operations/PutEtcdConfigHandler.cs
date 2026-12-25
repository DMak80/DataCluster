using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api.Operations;

// Тело PUT /api/etcd/config (arch/etcdnode/07-api.md §2 «Декларация состава»):
// {"nodes":N} — замещение декларации.
public sealed record PutEtcdConfigRequest([property: JsonPropertyName("nodes")] int Nodes);

// 409: итоговый состав ниже безопасного (external + N < 3).
public sealed class EtcdQuorumGuardException(int nodes, int external)
    : Exception($"unsafe membership: {external} external + {nodes} managed < 3 members (quorum guard, arch/etcdnode/07-api.md §1)");

// 400: N вне 0..7.
public sealed class EtcdConfigValidationException(string message) : Exception(message);

/// <summary>PUT /api/etcd/config (arch/etcdnode/07-api.md §2 «Декларация состава»):
/// валидация 0..7 → гвард кворума (external + N ≥ 3) → RMW /etcd/config по
/// mod_revision (нет ключа → txn version==0; проигрыш гонки → Failed-транзиент,
/// вызывающий отдаёт 503). created_unix — исходная метка появления декларации
/// (сохраняется при замене). Формат/ключи домена — EtcdDomainKeys
/// (DataCluster.EtcdNode.Core.Etcd); managed/external — EtcdContourMembers
/// (единый peer-URL-детект, DataCluster.EtcdNode.Core.Membership).</summary>
public sealed class PutEtcdConfigHandler(
    IEtcdGateway gateway,
    string[] endpoints,
    TimeProvider clock)
{
    public async Task<Result> HandleAsync(PutEtcdConfigRequest request, CancellationToken ct)
    {
        if (request.Nodes is < 0 or > 7)
            return Result.Failed(new EtcdConfigValidationException(
                $"nodes must be an integer in 0..7, got {request.Nodes}"));

        // Гвард кворума: итог external + managed ≥ 3 (external — члены без
        // managed-паттерна peer-URL; единый детект с процессами состава).
        var members = await MemberListWithFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var installationKv = await GetWithFailoverAsync(SettingsKeys.InstallationId, ct);
        if (!installationKv.IsSuccess)
            return Result.Failed(installationKv.Error!);
        var installationId = EtcdNodeName.TryParseInstallationId(installationKv.Value?.Value, out var id)
            ? id
            : (ushort?)null;
        var nodesRange = await RangeWithFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!nodesRange.IsSuccess)
            return Result.Failed(nodesRange.Error!);
        var used = EtcdNodesParser.ParseUsed(nodesRange.Value);
        var (_, external) = EtcdContourMembers.Build(members.Value, used, installationId);
        if (external.Count + request.Nodes < 3)
            return Result.Failed(new EtcdQuorumGuardException(request.Nodes, external.Count));

        var current = await GetWithFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
        if (!current.IsSuccess)
            return Result.Failed(current.Error!);

        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        TxnRequest txn;
        if (current.Value is { } kv)
        {
            // created_unix исходной декларации сохраняется (битый JSON → now).
            var createdUnix = EtcdConfigJson.Parse(kv.Value)?.CreatedUnix ?? now;
            txn = TxnRequest.Of(
                [TxnCompare.ModRevisionEqual(EtcdDomainKeys.ConfigKey, (long)kv.ModRevision)],
                [new TxnOp.Put(EtcdDomainKeys.ConfigKey, EtcdConfigJson.Serialize(request.Nodes, createdUnix), null)]);
        }
        else
        {
            txn = TxnRequest.Of(
                [TxnCompare.NotExists(EtcdDomainKeys.ConfigKey)],
                [new TxnOp.Put(EtcdDomainKeys.ConfigKey, EtcdConfigJson.Serialize(request.Nodes, now), null)]);
        }

        // Мутация (txn) — только на клиентский URL лидера etcd напрямую
        // (07-api.md §2 «Декларация состава»): клиент не знает, кто лидер, и
        // обращается к любому etcdNode; etcdNode адресует запись лидеру.
        // Чтения (member list, config) — по локальным endpoints. Лидер не
        // определён/недоступен — Failed (503), без fallback на localhost.
        var leader = await EtcdLeaderEndpoint.ResolveAsync(gateway, endpoints, ct);
        if (!leader.IsSuccess)
            return Result.Failed(leader.Error!);
        var written = await gateway.TxnAsync(leader.Value, txn, ct);
        if (!written.IsSuccess)
            return Result.Failed(written.Error!);
        return written.Value.Succeeded
            ? Result.Success()
            : Result.Failed(new ApplicationException(
                $"{EtcdDomainKeys.ConfigKey} changed since read (mod_revision mismatch) — retried by client"));
    }

    private async Task<Result<IReadOnlyList<EtcdMember>>> MemberListWithFailoverAsync(CancellationToken ct)
    {
        Result<IReadOnlyList<EtcdMember>> last = default;
        foreach (var endpoint in endpoints)
        {
            var list = await gateway.MemberListAsync(endpoint, ct);
            if (list.IsSuccess)
                return list;
            last = list;
        }
        return Result<IReadOnlyList<EtcdMember>>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result<Kv?>> GetWithFailoverAsync(string key, CancellationToken ct)
    {
        Result<Kv?> last = default;
        foreach (var endpoint in endpoints)
        {
            var got = await gateway.GetAsync(endpoint, key, ct);
            if (got.IsSuccess)
                return got;
            last = got;
        }
        return Result<Kv?>.Failed(last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result<IReadOnlyList<Kv>>> RangeWithFailoverAsync(string prefix, CancellationToken ct)
    {
        Result<IReadOnlyList<Kv>> last = default;
        foreach (var endpoint in endpoints)
        {
            var range = await gateway.RangeAsync(endpoint, prefix, ct);
            if (range.IsSuccess)
                return range;
            last = range;
        }
        return Result<IReadOnlyList<Kv>>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

}
