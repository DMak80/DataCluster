using System.Diagnostics;

namespace DataCluster.EtcdNode.App;

/// <summary>Graceful-stop контейнера etcdNode изнутри (POST /api/restart):
/// агент просит завершиться PID1 supervisord; supervisord штатно останавливает
/// etcd и агента и выходит; контейнер выходит сам — политика Docker Plain
/// (unless-stopped) / Swarm-сервиса (replicas=1, restart any) поднимает его.</summary>
public interface IContainerShutdown
{
    Task<Result> StopContainerFromInsideAsync(CancellationToken ct);
}

public sealed class SupervisordShutdown(Func<CancellationToken, Task<Result>>? sendSignal = null) : IContainerShutdown
{
    public const string SignalCommand = "kill -TERM 1";

    // Штатный managed-способ без P/Invoke: /bin/sh -c "kill -TERM 1" (kill —
    // встроенная команда sh); supervisord (PID1) получает SIGTERM и выполняет
    // штатное завершение дочерних программ (stopsignal=TERM, stopwaitsecs=15).
    internal static ProcessStartInfo CreateSignalStartInfo() => new("/bin/sh")
    {
        UseShellExecute = false,
        RedirectStandardError = true,
        ArgumentList = { "-c", SignalCommand },
    };

    public Task<Result> StopContainerFromInsideAsync(CancellationToken ct)
        => (sendSignal ?? SendAsync)(ct);

    private static async Task<Result> SendAsync(CancellationToken ct)
    {
        try
        {
            using var process = Process.Start(CreateSignalStartInfo());
            if (process is null)
                return Result.Failed(new ApplicationException("failed to start /bin/sh for supervisord shutdown"));
            await process.WaitForExitAsync(ct);
            return process.ExitCode == 0
                ? Result.Success()
                : Result.Failed(new ApplicationException($"/bin/sh {SignalCommand} exited {process.ExitCode}"));
        }
        catch (Exception e)
        {
            // Агент может быть остановлен supervisord одновременно с shell — контейнер
            // уже завершается; ошибку логирует RestartHandler, 202 уже отдан.
            return Result.Failed(e);
        }
    }
}
