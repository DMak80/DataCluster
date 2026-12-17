using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// POST /api/restart — graceful-stop контейнера etcdNode изнутри (N40):
// 202 сразу, затем SIGTERM PID1 supervisord; supervisord штатно останавливает
// etcd и агент, контейнер выходит сам — политика Docker Plain unless-stopped /
// Swarm-сервиса перезапускает его. НЕ docker stop/restart API.
public class RestartHandlerTests
{
    private sealed class RecordingShutdown : IContainerShutdown
    {
        public List<string> Calls { get; } = [];
        public Func<Result> Result { get; set; } = () => DataCluster.Shared.Core.Result.Success();
        public TaskCompletionSource<bool> Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Result> StopContainerFromInsideAsync(CancellationToken ct)
        {
            Calls.Add("sigterm-pid1");
            Called.TrySetResult(true);
            return Task.FromResult(Result());
        }
    }

    // Тестовый логгер: фиксирует записи и сигналит о первой Error-записи.
    private sealed class RecordingLogger : ILogger<RestartHandler>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public TaskCompletionSource<bool> ErrorLogged { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            lock (Entries)
                Entries.Add((logLevel, message, exception));
            if (logLevel == LogLevel.Error)
                ErrorLogged.TrySetResult(true);
        }
    }

    [Fact]
    public async Task Handle_ReturnsRestarting_AndDelayedSignalStopsContainerFromInside()
    {
        var shutdown = new RecordingShutdown();
        var handler = new RestartHandler(shutdown, "etcd-node-1", NullLogger<RestartHandler>.Instance,
            stopDelay: TimeSpan.FromMilliseconds(1));

        var dto = handler.Handle("operator");

        dto.Restarting.Should().BeTrue();
        (await shutdown.Called.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken)).Should().BeTrue();
        shutdown.Calls.Should().ContainSingle().Which.Should().Be("sigterm-pid1");
    }

    [Fact]
    public async Task Handle_SignalFailure_IsLoggedAndDoesNotThrow()
    {
        var shutdown = new RecordingShutdown
        {
            Result = () => DataCluster.Shared.Core.Result.Failed(new ApplicationException("signal failed")),
        };
        var logger = new RecordingLogger();
        var handler = new RestartHandler(shutdown, "etcd-node-1", logger,
            stopDelay: TimeSpan.FromMilliseconds(1));

        var dto = handler.Handle(null);

        dto.Restarting.Should().BeTrue();
        (await shutdown.Called.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken)).Should().BeTrue();
        shutdown.Calls.Should().ContainSingle();
        (await logger.ErrorLogged.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken))
            .Should().BeTrue("shutdown failure is logged at Error level");
        logger.Entries.Should().ContainSingle(e =>
            e.Level == LogLevel.Error
            && e.Message.Contains("signal failed", StringComparison.Ordinal)
            && e.Exception != null);
    }
}
