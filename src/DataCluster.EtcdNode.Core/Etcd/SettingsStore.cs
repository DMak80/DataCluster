using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Писатель ветки /settings/** (bootstrap): txn-записи ТОЛЬКО
/// отсутствующих ключей (Compare NotExists + Put в success-ветке). Частичное
/// применение допустимо — каждый ключ независимое условие отсутствия
/// (arch/etcdnode/00-etcd-contract.md §5). Существующие ключи не
/// перезаписываются: повторный bootstrap НЕ затирает ручные/продовые
/// настройки.</summary>
public static class SettingsStore
{
    /// <summary>Пишет отсутствующие ключи; возвращает число записанных.
    /// Отказ etcd — Failed (частично записанные ключи остаются — каждый ключ
    /// идемпотентен, повтор доводит).</summary>
    public static async Task<Result<int>> WriteMissingAsync(
        IEtcdGateway gateway, string endpoint,
        IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        var written = 0;
        foreach (var (key, value) in values.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var txn = await gateway.TxnAsync(
                endpoint,
                TxnRequest.Of(
                    [TxnCompare.NotExists(key)],
                    [new TxnOp.Put(key, value, null)]),
                ct);
            if (!txn.IsSuccess)
                return Result<int>.Failed(txn.Error!);
            if (txn.Value.Succeeded)
                written++;
        }

        return Result<int>.Success(written);
    }
}
