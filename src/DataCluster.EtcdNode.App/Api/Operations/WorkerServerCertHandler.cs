using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Tls;

namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed class WorkerServerCertUnknownTypeException(string message) : Exception(message);
public sealed class WorkerServerCertNotLeaderException(string message) : Exception(message);

public sealed record WorkerServerCertItemResponse(
    [property: JsonPropertyName("instance")] string Instance,
    [property: JsonPropertyName("generated")] bool Generated,
    [property: JsonPropertyName("updated_unix")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? UpdatedUnix);

public sealed record WorkerServerCertResponse(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("generated")] bool Generated,
    [property: JsonPropertyName("items")] IReadOnlyList<WorkerServerCertItemResponse> Items);

/// <summary>Панельные операции POST/GET .../server-cert
/// (arch/etcdnode/07-api.md §2, processes/k-worker-server-cert.md §1–§3):
/// проверка типа и лидерства, делегирование ядру issuance, ответ только
/// фактами по контейнерам без закрытых ключей.</summary>
public sealed class WorkerServerCertHandler(
    WorkerServerCertIssuer issuer,
    Func<bool> isLeader,
    IReadOnlyCollection<string> registeredTypes)
{
    public async Task<Result<WorkerServerCertResponse>> GenerateAsync(string type, CancellationToken ct)
    {
        if (!IsRegistered(type))
            return Result<WorkerServerCertResponse>.Failed(
                new WorkerServerCertUnknownTypeException($"неизвестный тип воркера: {type}"));
        if (!isLeader())
            return Result<WorkerServerCertResponse>.Failed(
                new WorkerServerCertNotLeaderException("генерацию выполняет только лидер под /etcd/leader"));
        return await MapAsync(issuer.GenerateAsync(type, ct));
    }

    public async Task<Result<WorkerServerCertResponse>> GetAsync(string type, CancellationToken ct)
    {
        if (!IsRegistered(type))
            return Result<WorkerServerCertResponse>.Failed(
                new WorkerServerCertUnknownTypeException($"неизвестный тип воркера: {type}"));
        return await MapAsync(issuer.GetStateAsync(type, ct));
    }

    private bool IsRegistered(string type)
        => registeredTypes.Contains(type, StringComparer.Ordinal);

    private static async Task<Result<WorkerServerCertResponse>> MapAsync(
        Task<Result<WorkerServerCertBatch>> pending)
    {
        var batch = await pending;
        if (!batch.IsSuccess)
            return Result<WorkerServerCertResponse>.Failed(batch.Error!);
        var items = batch.Value.Items
            .Select(i => new WorkerServerCertItemResponse(i.Instance, i.Generated, i.UpdatedUnix))
            .ToArray();
        return Result<WorkerServerCertResponse>.Success(
            new WorkerServerCertResponse(batch.Value.Type, batch.Value.Generated, items));
    }
}
