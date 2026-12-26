using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.App.Api.Operations;

// Тело ответа PUT /api/admin-panel/workers/{type}/count
// (arch/etcdnode/07-api.md §2 «Тела операций»).
public sealed record WorkerCountResponse(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("count")] int Count);

// 400: невалидное тело (отрицательное/дробное/отсутствующее count, битый JSON).
public sealed class WorkerCountValidationException(string message) : Exception(message);

/// <summary>PUT /api/admin-panel/workers/{type}/count (arch/etcdnode/07-api.md §2,
/// 00-etcd-contract.md §2/§6.2): 404 для неизвестного типа, 400 для невалидного
/// тела, для etcdnode — отображение на /etcd/config через PutEtcdConfigHandler
/// с гвардом кворума, для прочих типов — RMW по mod_revision ключа
/// /workers/counts/&lt;type&gt; (ключа нет — txn NotExists). Мутация (txn)
/// адресуется клиентскому URL лидера etcd напрямую, чтения — локальным
/// endpoints; проигранная гонка — transient Failed (503), клиент повторяет.</summary>
public sealed class WorkerCountHandler(
    IEtcdGateway gateway, string[] endpoints,
    PutEtcdConfigHandler configHandler, TimeProvider clock)
{
    public async Task<Result<WorkerCountResponse>> HandleAsync(
        string type, Stream body, CancellationToken ct)
    {
        if (!WorkerTypes.IsKnown(type))
            return Result<WorkerCountResponse>.Failed(new UnknownWorkerTypeException(type));

        int count;
        try
        {
            using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("count", out var prop) ||
                prop.ValueKind != JsonValueKind.Number ||
                !prop.TryGetInt32(out count) ||
                count < 0)
                return Result<WorkerCountResponse>.Failed(new WorkerCountValidationException(
                    "count must be a non-negative integer"));
        }
        catch (JsonException e)
        {
            return Result<WorkerCountResponse>.Failed(new WorkerCountValidationException(e.Message));
        }

        // Для etcdnode каноническое хранилище числа — /etcd/config: отдельный
        // ключ /workers/counts/etcdnode не пишется (00-etcd-contract.md §6.2).
        if (type == "etcdnode")
        {
            var mapped = await configHandler.HandleAsync(new PutEtcdConfigRequest(count), ct);
            if (!mapped.IsSuccess)
                return Result<WorkerCountResponse>.Failed(mapped.Error switch
                {
                    EtcdConfigValidationException e => new WorkerCountValidationException(e.Message),
                    _ => mapped.Error!,
                });
            return Result<WorkerCountResponse>.Success(new WorkerCountResponse(type, count));
        }

        var key = WorkerCountKeys.CountKey(type);
        Kv? current = null;
        Result<Kv?> last = default;
        foreach (var endpoint in endpoints)
        {
            var got = await gateway.GetAsync(endpoint, key, ct);
            if (got.IsSuccess)
            {
                current = got.Value;
                break;
            }
            last = got;
        }
        if (!last.IsSuccess)
            return Result<WorkerCountResponse>.Failed(last.Error!);

        var txn = TxnRequest.Of(
            [current is { } kv
                ? TxnCompare.ModRevisionEqual(key, (long)kv.ModRevision)
                : TxnCompare.NotExists(key)],
            [new TxnOp.Put(key, count.ToString(CultureInfo.InvariantCulture), null)]);

        var leader = await EtcdLeaderEndpoint.ResolveAsync(gateway, endpoints, ct);
        if (!leader.IsSuccess)
            return Result<WorkerCountResponse>.Failed(leader.Error!);
        var written = await gateway.TxnAsync(leader.Value, txn, ct);
        if (!written.IsSuccess)
            return Result<WorkerCountResponse>.Failed(written.Error!);
        return written.Value.Succeeded
            ? Result<WorkerCountResponse>.Success(new WorkerCountResponse(type, count))
            : Result<WorkerCountResponse>.Failed(new ApplicationException(
                $"{key} changed since read (mod_revision mismatch at {clock.GetUtcNow():O}) — retried by client"));
    }
}
