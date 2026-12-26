using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Чтение и запись координационных отметок через etcd без кэша,
/// обычным ключом без lease (arch/etcdnode/00-etcd-contract.md §1–§2,
/// processes/j-worker-coordination.md §1).</summary>
public sealed class WorkerCoordinationStore(IEtcdGateway gateway)
{
    public async Task<Result<IReadOnlyDictionary<string, WorkerHeartbeat>>> ReadHeartbeatsAsync(
        string type, string endpoint, CancellationToken ct)
    {
        var range = await gateway.RangeAsync(endpoint, WorkerCoordinationKeys.HeartbeatsPrefix(type), ct);
        if (!range.IsSuccess)
            return Result<IReadOnlyDictionary<string, WorkerHeartbeat>>.Failed(range.Error!);

        var heartbeats = new Dictionary<string, WorkerHeartbeat>(StringComparer.Ordinal);
        foreach (var kv in range.Value)
        {
            if (!WorkerCoordinationKeys.TryParseHeartbeat(kv.Key, out var keyType, out var instance) ||
                !string.Equals(keyType, type, StringComparison.Ordinal))
                continue;

            if (WorkerHeartbeat.TryParse(kv.Value) is { } heartbeat)
                heartbeats[instance] = heartbeat;
        }

        return Result<IReadOnlyDictionary<string, WorkerHeartbeat>>.Success(heartbeats);
    }

    public Task<Result> WriteHeartbeatAsync(
        string type, string instance, WorkerHeartbeat heartbeat, string endpoint, CancellationToken ct)
        => gateway.PutAsync(
            endpoint,
            WorkerCoordinationKeys.Heartbeat(type, instance),
            heartbeat.ToJson(),
            lease: null,
            ct);

    /// <summary>Удаление отметки только остановленного экземпляра воркера
    /// (arch/etcdnode/11-workers.md §2, processes/i-worker-reconcile.md §2).</summary>
    public Task<Result> DeleteHeartbeatAsync(string type, string instance, string endpoint, CancellationToken ct)
        => gateway.DeleteAsync(endpoint, WorkerCoordinationKeys.Heartbeat(type, instance), prefix: false, ct);
}
