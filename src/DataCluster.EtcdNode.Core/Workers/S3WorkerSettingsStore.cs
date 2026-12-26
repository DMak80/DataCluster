using System.Text;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Workers;

// Gateway-операции настроек S3Worker через локальный etcd агента с кредами root
// (arch/etcdnode/00-etcd-contract.md §2, 07-api.md §2).
public sealed class S3WorkerSettingsStore(IEtcdGateway gateway)
{
    // Атомарная батч-запись одним txn без compare; значения уже декодированы в UTF-8 вызывающим.
    public async Task<Result<int>> WriteBatchAsync(
        IReadOnlyList<(string Key, string Value)> items, CancellationToken ct)
    {
        var req = TxnRequest.Of([], items.Select(i => (TxnOp)new TxnOp.Put(i.Key, i.Value, null)).ToArray());
        var txn = await gateway.TxnAsync(EtcdDomainKeys.LocalEndpoint, req, ct);
        if (!txn.IsSuccess)
            return Result<int>.Failed(txn.Error!);
        return txn.Value.Succeeded
            ? Result<int>.Success(items.Count)
            : Result<int>.Failed(new ApplicationException("settings batch txn rejected"));
    }

    // Чтение по уникальным префиксам, дедупликация и сортировка Ordinal.
    public async Task<Result<IReadOnlyList<S3WorkerReadItem>>> ReadAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        var found = await CollectAsync(prefixes, ct);
        if (!found.IsSuccess)
            return Result<IReadOnlyList<S3WorkerReadItem>>.Failed(found.Error!);

        var items = found.Value.Values
            .Select(kv => new S3WorkerReadItem(
                kv.Key,
                Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value)),
                kv.ModRevision,
                kv.Version))
            .ToArray();
        return Result<IReadOnlyList<S3WorkerReadItem>>.Success(items);
    }

    // Удаление по точным ключам из уникальных префиксов одним txn.
    public async Task<Result<int>> DeleteAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        var found = await CollectAsync(prefixes, ct);
        if (!found.IsSuccess)
            return Result<int>.Failed(found.Error!);
        if (found.Value.Count == 0)
            return Result<int>.Success(0);

        var req = TxnRequest.Of(
            [], found.Value.Keys.Select(k => (TxnOp)new TxnOp.Delete(k, Prefix: false)).ToArray());
        var txn = await gateway.TxnAsync(EtcdDomainKeys.LocalEndpoint, req, ct);
        if (!txn.IsSuccess)
            return Result<int>.Failed(txn.Error!);
        return txn.Value.Succeeded
            ? Result<int>.Success(found.Value.Count)
            : Result<int>.Failed(new ApplicationException("settings delete txn rejected"));
    }

    private async Task<Result<SortedDictionary<string, Kv>>> CollectAsync(
        IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        var found = new SortedDictionary<string, Kv>(StringComparer.Ordinal);
        foreach (var prefix in prefixes.Distinct(StringComparer.Ordinal))
        {
            var range = await gateway.RangeAsync(EtcdDomainKeys.LocalEndpoint, prefix, ct);
            if (!range.IsSuccess)
                return Result<SortedDictionary<string, Kv>>.Failed(range.Error!);
            foreach (var kv in range.Value)
                found[kv.Key] = kv;
        }

        return Result<SortedDictionary<string, Kv>>.Success(found);
    }
}
