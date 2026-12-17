using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record RestartDto(bool Restarting);

// POST /api/restart (arch/etcdnode/07-api.md §2):
// 202 → пауза 1 с → graceful-stop контейнера etcdNode изнутри через
// IContainerShutdown (SIGTERM PID1 supervisord → supervisord штатно гасит etcd
// и агента → контейнер выходит). Перезапуск делает политика Docker Plain
// unless-stopped / Swarm-сервиса (replicas=1, restart any); явный docker stop
// не используется (он помечает контейнер остановленным и unless-stopped его
// не поднимает — это примитив seed STOPPING StopSelfAsync). Ошибка сигнала
// логируется, 202 уже отдан; в etcd ничего не пишет.
public sealed class RestartHandler(
    IContainerShutdown shutdown,
    string nodeName,
    ILogger<RestartHandler> logger,
    TimeSpan? stopDelay = null)
{
    public RestartDto Handle(string? requestedBy)
    {
        logger.LogInformation(
            "POST /api/restart: graceful container stop requested (node {Node}, operator {Operator})",
            nodeName, requestedBy ?? "unknown");
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(stopDelay ?? TimeSpan.FromSeconds(1));
                var stopped = await shutdown.StopContainerFromInsideAsync(CancellationToken.None);
                if (!stopped.IsSuccess)
                    logger.LogError(stopped.Error, "POST /api/restart: graceful container stop failed: {Message}",
                        stopped.Error?.Message);
            }
            catch (Exception e)
            {
                logger.LogError(e, "POST /api/restart: delayed container stop failed");
            }
        });
        return new RestartDto(true);
    }
}
