using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Loops;

/// <summary>Процесс J: лидер EtcdNode формирует отметки живости типа <c>etcdnode</c>
/// из lease-ключей /etcd/instances/&lt;id&gt;, /etcd/api/&lt;id&gt; и /etcd/leader
/// (arch/etcdnode/processes/j-worker-coordination.md §1,
/// 12-worker-coordination.md §1, 08-operability.md §1). Новых ключей и клеймов
/// не вводит, отметки не удаляет (J §4).</summary>
public sealed class WorkerCoordinationProcess(
    IEtcdGateway gateway,
    WorkerCoordinationStore store,
    TimeProvider time,
    ILogger<WorkerCoordinationProcess> logger)
{
    private const string WorkerType = "etcdnode";

    public async Task<Result> TickAsync(CancellationToken ct)
    {
        var observedUnix = time.GetUtcNow().ToUnixTimeSeconds();

        var instances = await gateway.RangeAsync(
            EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.InstancesPrefix, ct);
        if (!instances.IsSuccess)
            return Result.Failed(instances.Error!);

        var apis = await gateway.RangeAsync(
            EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.ApiPrefix, ct);
        if (!apis.IsSuccess)
            return Result.Failed(apis.Error!);

        var leader = await gateway.GetAsync(
            EtcdDomainKeys.LocalEndpoint, EtcdDomainKeys.LeaderKey, ct);
        if (!leader.IsSuccess)
            return Result.Failed(leader.Error!);

        var leaderInstance = leader.Value is { } leaderKv
            ? TryParseInstance(leaderKv.Value)
            : null;

        var liveInstances = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in instances.Value)
        {
            if (kv.Key.StartsWith(EtcdDomainKeys.InstancesPrefix, StringComparison.Ordinal) &&
                kv.Key[EtcdDomainKeys.InstancesPrefix.Length..] is { Length: > 0 } id)
                liveInstances.Add(id);
        }

        foreach (var kv in apis.Value)
        {
            if (!kv.Key.StartsWith(EtcdDomainKeys.ApiPrefix, StringComparison.Ordinal) ||
                kv.Key[EtcdDomainKeys.ApiPrefix.Length..] is not { Length: > 0 } keyId)
                continue;

            if (TryParseApi(kv.Value) is not { } api)
                continue;

            var instance = api.Instance ?? keyId;
            if (!liveInstances.Contains(instance))
                continue;

            var heartbeat = new WorkerHeartbeat(
                api.Url,
                string.Equals(leaderInstance, instance, StringComparison.Ordinal),
                observedUnix,
                time.GetUtcNow().ToUnixTimeSeconds());

            var written = await store.WriteHeartbeatAsync(
                WorkerType, instance, heartbeat, EtcdDomainKeys.LocalEndpoint, ct);
            if (!written.IsSuccess)
            {
                logger.LogWarning(
                    "Worker coordination heartbeat write failed: type={WorkerType}, instance={Instance}, reason={Reason}",
                    WorkerType, instance, written.Error!.Message);
                return Result.Failed(written.Error);
            }
        }

        return Result.Success();
    }

    private static string? TryParseInstance(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("instance", out var prop) ||
                prop.ValueKind != JsonValueKind.String)
                return null;

            return prop.GetString() is { Length: > 0 } instance ? instance : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (string Url, string? Instance)? TryParseApi(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("url", out var urlProp) ||
                urlProp.ValueKind != JsonValueKind.String ||
                urlProp.GetString() is not { } url ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(uri.Host))
                return null;

            string? instance = null;
            if (root.TryGetProperty("instance", out var instanceProp) &&
                instanceProp.ValueKind == JsonValueKind.String &&
                instanceProp.GetString() is { Length: > 0 } value)
                instance = value;

            return (url, instance);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
