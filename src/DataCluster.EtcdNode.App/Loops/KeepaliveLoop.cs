using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DataCluster.Shared.Core.HealthChecks;

namespace DataCluster.EtcdNode.App.Loops;

/// <summary>
/// Цикл продления координации (arch/etcdnode/08-operability.md §3): запускает фоновый keepalive-контур
/// ClaimStore (все удерживаемые lease + instance-ключ /etcd/instances/&lt;id&gt;
/// + дискавери /etcd/api/&lt;id&gt;) и живёт heartbeat-тиками для
/// наблюдаемости. Смерть процесса гасит lease'ы ≤15 с (takeover другим инстансом).
/// Единственный владелец старта/диспоуза ClaimStore в процессе.
/// </summary>
internal sealed class KeepaliveLoop(
    EtcdNodeOptionsProvider options,
    ClaimStore claims,
    ILogger<KeepaliveLoop> logger,
    HealthState health,
    EtcdAuthGate authGate,
    DataCluster.Shared.Metrics.Worker.WorkerMetricsInstrumentation metrics) : BackgroundService, IHealthCheckService
{
    public bool Inited { get; private set; }

    public bool Working { get; private set; }

    public Result StatusError { get; private set; } = Result.Success();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Гейт auth (задача 6, g §1): цикл не стартует, пока EtcdAuthProcess не
        // подтвердил креды; /healthz открыт и во время бутстрапа.
        try
        {
            await authGate.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return; // остановка хоста во время бутстрапа — цикл не стартовал
        }

        Inited = true;
        try
        {
            Working = true;
            await claims.StartAsync(stoppingToken); // единственный владелец старта/диспоуза ClaimStore в процессе
            logger.LogInformation("keepalive loop started: instance {InstanceId}", claims.InstanceId);
            while (!stoppingToken.IsCancellationRequested)
            {
                // healthz = «последний тик» (живой-Ф7, симметрия остальных циклов):
                // проход контура жив — ошибка прошлого тика (если появится) гасится.
                StatusError = Result.Success();
                health.MarkKeepaliveTick();
                metrics.LoopTick("keepalive", ok: true);
                await Task.Delay(TimeSpan.FromSeconds(options.Current.Loops.KeepaliveSec), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // штатная остановка host'а
        }
        finally
        {
            Working = false;
            await claims.DisposeAsync(); // ревокает lease /etcd/{leader,instances,api}, гварды отменяются
        }
    }
}
