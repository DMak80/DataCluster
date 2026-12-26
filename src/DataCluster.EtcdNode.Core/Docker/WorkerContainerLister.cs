using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Docker;

/// <summary>Атрибутированный контейнер воркера: идентификатор экземпляра и
/// DNS-имя в единой сети контура (arch/etcdnode/11-workers.md §3, §5).</summary>
public sealed record WorkerContainerInfo(string Instance, string DnsName);

/// <summary>Перечисление атрибутированных контейнеров типа по docker-факту
/// (arch/etcdnode/11-workers.md §3: метки managed/type/instance;
/// processes/k-worker-server-cert.md §1: вход процесса K).</summary>
public sealed class WorkerContainerLister(
    IDockerEngine engine, string network, ILogger<WorkerContainerLister> logger)
{
    public async Task<Result<IReadOnlyList<WorkerContainerInfo>>> ListByTypeAsync(
        string type, CancellationToken ct)
    {
        var listed = await engine.ListContainersAsync("", all: true, ct);
        if (!listed.IsSuccess)
        {
            logger.LogWarning("не удалось перечислить контейнеры docker: {Error}", listed.Error?.Message);
            return Result<IReadOnlyList<WorkerContainerInfo>>.Failed(listed.Error!);
        }

        var found = new Dictionary<string, WorkerContainerInfo>(StringComparer.Ordinal);
        foreach (var container in listed.Value)
        {
            var labels = container.Labels;
            if (labels is null
                || !labels.TryGetValue("datacluster.managed", out var managed)
                || !string.Equals(managed, "true", StringComparison.Ordinal)
                || !labels.TryGetValue("datacluster.worker.type", out var workerType)
                || !string.Equals(workerType, type, StringComparison.Ordinal)
                || !labels.TryGetValue("datacluster.worker.instance", out var instance)
                || string.IsNullOrWhiteSpace(instance))
                continue;

            var dnsName = container.Names.FirstOrDefault()?.TrimStart('/');
            if (string.IsNullOrEmpty(dnsName))
                continue;

            var inspect = await engine.InspectContainerAsync(container.Id, ct);
            if (!inspect.IsSuccess)
            {
                logger.LogWarning("не удалось проинспектировать контейнер {ContainerId}: {Error}",
                    container.Id, inspect.Error?.Message);
                return Result<IReadOnlyList<WorkerContainerInfo>>.Failed(inspect.Error!);
            }

            // Fail-closed: контейнер вне сети контура или без данных о сетях
            // не попадает в перечень (DNS-имя не будет доступно воркерам).
            if (inspect.Value.Networks?.Contains(network, StringComparer.Ordinal) != true)
            {
                logger.LogDebug("контейнер {ContainerId} исключён: нет сети {Network}",
                    container.Id, network);
                continue;
            }

            found.TryAdd(instance, new WorkerContainerInfo(instance, dnsName));
        }

        return Result<IReadOnlyList<WorkerContainerInfo>>.Success(
            found.Values.OrderBy(i => i.Instance, StringComparer.Ordinal).ToArray());
    }
}
