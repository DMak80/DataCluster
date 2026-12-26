using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.EtcdNode.App.Api.Operations;

// Неизвестный тип воркера — 404 (arch/etcdnode/07-api.md §2,
// processes/enums.md §9).
public sealed class UnknownWorkerTypeException(string type)
    : Exception($"Unknown worker type: {type}");

// Ответ GET /api/admin-panel/workers/{type} (07-api.md §2):
// {"items":[{"instance","address","status","leader","last_seen_unix"}]}.
// Конвертер обеспечивает snake_case поля элемента без правки типа из Core.
public sealed record AdminPanelWorkersResponse(
    [property: JsonConverter(typeof(WorkerAddressStatusItemsConverter))]
    IReadOnlyList<WorkerAddressStatusItem> Items);

public sealed class WorkerAddressStatusItemsConverter
    : JsonConverter<IReadOnlyList<WorkerAddressStatusItem>>
{
    public override IReadOnlyList<WorkerAddressStatusItem> Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException("Только сериализация ответа панели.");

    public override void Write(
        Utf8JsonWriter writer, IReadOnlyList<WorkerAddressStatusItem> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value)
        {
            writer.WriteStartObject();
            writer.WriteString("instance", item.Instance);
            writer.WriteString("address", item.Address);
            writer.WriteString("status", item.Status);
            writer.WriteBoolean("leader", item.Leader);
            writer.WriteNumber("last_seen_unix", item.LastSeenUnix);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}

// Выдача адресов, статусов и наблюдаемого лидера по типу без кэша
// (arch/etcdnode/07-api.md §2, 12-worker-coordination.md §2–§3,
// processes/j-worker-coordination.md §1–§3).
public sealed class AdminPanelWorkersHandler(
    WorkerCoordinationStore store,
    EtcdNodeOptionsProvider options,
    TimeProvider time)
{
    public async Task<Result<AdminPanelWorkersResponse>> HandleAsync(string type, CancellationToken ct)
    {
        if (!WorkerTypes.IsKnown(type))
            return Result<AdminPanelWorkersResponse>.Failed(new UnknownWorkerTypeException(type));

        var read = await store.ReadHeartbeatsAsync(type, EtcdDomainKeys.LocalEndpoint, ct);
        if (!read.IsSuccess)
            return Result<AdminPanelWorkersResponse>.Failed(read.Error!);

        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var w = options.Current.Workers;
        var items = WorkerCoordinationRules.BuildItems(read.Value, now, w.ActiveSec, w.UnreachableSec);
        return Result<AdminPanelWorkersResponse>.Success(new AdminPanelWorkersResponse(items));
    }
}
