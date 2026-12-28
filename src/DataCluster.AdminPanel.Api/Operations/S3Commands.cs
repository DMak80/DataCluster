using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>Снапшот S3-проекции ещё не собран: API отвечает 503.</summary>
public sealed class S3SnapshotNotReadyException()
    : Exception("etcd snapshot has not been collected yet");

/// <summary>Запрошенный S3-кластер отсутствует в проекции: 404.</summary>
public sealed class S3ClusterNotFoundException(string name)
    : Exception($"S3 cluster '{name}' not found");

/// <summary>Некорректное тело запроса S3-раздела: 400.</summary>
public sealed class S3InvalidRequestException(string message) : Exception(message);

/// <summary>
/// Команды S3-раздела: чтение из EtcdSnapshot.S3Clusters и 10 мутаций канала 2
/// (arch/adminpanel/03-panels.md §1, processes/o-s3-worker-channel2.md).
/// </summary>
public sealed class S3Commands(IChannel2S3WorkerClient channel2, ISnapshotStore store)
{
    private const string ClustersPath = "/api/s3/clusters";

    public Result<IReadOnlyList<S3ClusterSummaryDto>> ListAsync()
    {
        var snapshot = store.Current;
        if (snapshot is null)
            return Result<IReadOnlyList<S3ClusterSummaryDto>>.Failed(new S3SnapshotNotReadyException());
        return Result<IReadOnlyList<S3ClusterSummaryDto>>.Success(
            [.. snapshot.S3Clusters.Select(S3Dtos.ToSummary)]);
    }

    public Result<S3ClusterDto> GetAsync(string cluster)
    {
        var snapshot = store.Current;
        if (snapshot is null)
            return Result<S3ClusterDto>.Failed(new S3SnapshotNotReadyException());
        var found = snapshot.S3Clusters.FirstOrDefault(
            c => string.Equals(c.Name, cluster, StringComparison.Ordinal));
        return found is null
            ? Result<S3ClusterDto>.Failed(new S3ClusterNotFoundException(cluster))
            : Result<S3ClusterDto>.Success(S3Dtos.ToDetails(found));
    }

    public ValueTask<Result<WorkerApiResult>> CreateAsync(
        CreateS3ClusterPanelRequest request, CancellationToken ct)
    {
        if (request is null)
            return Invalid("Invalid body");
        if (!S3Dtos.IsValidName(request.Name))
            return Invalid("Invalid cluster name");
        var instances = request.Instances ?? [];
        if (instances.Count > 9)
            return Invalid("At most 9 instances are allowed");
        foreach (var instance in instances)
        {
            if (instance is null || !S3Dtos.IsValidName(instance.Name) || !S3Dtos.IsValidPlacement(instance.Placement))
                return Invalid("Invalid instance");
        }

        return SendAsync(HttpMethod.Post, ClustersPath, S3Dtos.CreateWorkerBody(request), ct);
    }

    public ValueTask<Result<WorkerApiResult>> DeleteAsync(string cluster, CancellationToken ct)
        => SendAsync(HttpMethod.Delete, $"{ClustersPath}/{Escape(cluster)}", null, ct);

    public ValueTask<Result<WorkerApiResult>> AddNodeAsync(
        string cluster, AddS3NodePanelRequest request, CancellationToken ct)
    {
        if (request is null || !S3Dtos.IsValidName(request.Name) || !S3Dtos.IsValidPlacement(request.Placement))
            return Invalid("Invalid instance");
        return SendAsync(
            HttpMethod.Post, $"{ClustersPath}/{Escape(cluster)}/nodes", S3Dtos.AddNodeWorkerBody(request), ct);
    }

    public ValueTask<Result<WorkerApiResult>> RemoveNodeAsync(
        string cluster, string node, CancellationToken ct)
        => SendAsync(
            HttpMethod.Delete, $"{ClustersPath}/{Escape(cluster)}/nodes/{Escape(node)}", null, ct);

    public ValueTask<Result<WorkerApiResult>> UpdateResourcesAsync(
        string cluster, string node, UpdateS3ResourcesPanelRequest request, CancellationToken ct)
    {
        if (request is null)
            return Invalid("Invalid body");
        return SendAsync(
            HttpMethod.Put,
            $"{ClustersPath}/{Escape(cluster)}/nodes/{Escape(node)}/resources",
            S3Dtos.UpdateResourcesWorkerBody(request), ct);
    }

    public ValueTask<Result<WorkerApiResult>> PutLinksAsync(
        string cluster, PutS3LinksPanelRequest request, CancellationToken ct)
    {
        if (request?.Links is null)
            return Invalid("Invalid body");
        var seen = new HashSet<(string A, string B)>();
        foreach (var link in request.Links)
        {
            if (link is null || string.IsNullOrEmpty(link.A) || string.IsNullOrEmpty(link.B)
                || string.Equals(link.A, link.B, StringComparison.Ordinal)
                || !seen.Add((link.A, link.B)))
                return Invalid("Invalid links");
        }

        return SendAsync(
            HttpMethod.Put, $"{ClustersPath}/{Escape(cluster)}/links", S3Dtos.PutLinksWorkerBody(request), ct);
    }

    public ValueTask<Result<WorkerApiResult>> DenyAsync(string cluster, string node, CancellationToken ct)
        => SendAsync(
            HttpMethod.Post, $"{ClustersPath}/{Escape(cluster)}/nodes/{Escape(node)}/deny", null, ct);

    public ValueTask<Result<WorkerApiResult>> AllowAsync(string cluster, string node, CancellationToken ct)
        => SendAsync(
            HttpMethod.Post, $"{ClustersPath}/{Escape(cluster)}/nodes/{Escape(node)}/allow", null, ct);

    public ValueTask<Result<WorkerApiResult>> RotationsAsync(string cluster, CancellationToken ct)
        => SendAsync(HttpMethod.Post, $"{ClustersPath}/{Escape(cluster)}/rotations", null, ct);

    public ValueTask<Result<WorkerApiResult>> SyncProbeAsync(string cluster, CancellationToken ct)
        => SendAsync(HttpMethod.Post, $"{ClustersPath}/{Escape(cluster)}/sync-probe", null, ct);

    private static ValueTask<Result<WorkerApiResult>> Invalid(string message)
        => ValueTask.FromResult(Result<WorkerApiResult>.Failed(new S3InvalidRequestException(message)));

    private async ValueTask<Result<WorkerApiResult>> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        try
        {
            var response = await channel2.SendAsync(method, path, body, ct);
            return Result<WorkerApiResult>.Success(response);
        }
        catch (Channel2AgentException e)
        {
            return Result<WorkerApiResult>.Failed(new WorkerProblemDetails(e.StatusCode, e.Body));
        }
        catch (WorkerApiUnavailableException e)
        {
            return Result<WorkerApiResult>.Failed(e);
        }
    }

    private static string Escape(string segment)
        => Uri.EscapeDataString(segment ?? string.Empty);
}
