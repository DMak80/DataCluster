using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Автомат H — останов узла (arch/etcdnode/processes/h-node-stop.md §1–§4;
// состояния — enums.md §8). Состояние только в памяти; docker-stop — через
// IContainerSelfStop; повторный запрос идемпотентен, повторный docker-stop
// не запускается; StopFailed повторяется на следующем тике.
public class NodeStopProcessTests
{
    private const string NodeName = "etcd-node-00a3-7f3c9a21b4e60d58";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(2);

    // Локальный fake IContainerSelfStop: очередь результатов (в т.ч. ещё не
    // завершённых Task), счётчик вызовов, запись имени узла; FirstCall/SecondCall
    // завершаются при 1-м/2-м вызове (ожидание в тестах RunAsync).
    private sealed class FakeSelfStop : IContainerSelfStop
    {
        private readonly Queue<Func<CancellationToken, Task<Result>>> _results = new();
        private int _calls;
        private string? _lastNodeName;

        public int Calls => Volatile.Read(ref _calls);

        public string? LastNodeName => Volatile.Read(ref _lastNodeName);

        public TaskCompletionSource<bool> FirstCall { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> SecondCall { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Enqueue(Result result) => _results.Enqueue(_ => Task.FromResult(result));

        public void Enqueue(Task<Result> pending) => _results.Enqueue(_ => pending);

        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
        {
            var call = Interlocked.Increment(ref _calls);
            Volatile.Write(ref _lastNodeName, nodeName);
            if (call == 1)
                FirstCall.TrySetResult(true);
            if (call == 2)
                SecondCall.TrySetResult(true);
            var next = _results.Count > 0
                ? _results.Dequeue()
                : _ => Task.FromResult(Result.Success());
            return next(ct);
        }
    }

    // Поллинг по факту: шаг 10 мс до State == expected, не дольше timeout;
    // без фиксированных sleep.
    private static async Task WaitStateAsync(NodeStopProcess process, NodeStopState expected, TimeSpan timeout)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeoutCts.CancelAfter(timeout);
        while (process.State != expected)
            await Task.Delay(TimeSpan.FromMilliseconds(10), timeoutCts.Token);
    }

    // --- 1: запрос из Running переводит в StopRequested, docker не вызывается. ---
    [Fact]
    public void RequestStop_FromRunning_BecomesStopRequested_WithoutDockerCall()
    {
        var fake = new FakeSelfStop();
        var process = new NodeStopProcess(fake, NodeName);

        process.State.Should().Be(NodeStopState.Running);
        process.RequestStop();

        process.State.Should().Be(NodeStopState.StopRequested);
        fake.Calls.Should().Be(0);
    }

    // --- 2: тик в StopRequested выполняет docker-stop ровно один раз → Stopped. ---
    [Fact]
    public async Task Tick_StopRequested_CallsDockerStopOnce_BecomesStopped()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeSelfStop();
        fake.Enqueue(Result.Success());
        var process = new NodeStopProcess(fake, NodeName);
        process.RequestStop();

        var state = await process.TickAsync(ct);

        state.Should().Be(NodeStopState.Stopped);
        process.State.Should().Be(NodeStopState.Stopped);
        fake.Calls.Should().Be(1);
        fake.LastNodeName.Should().Be(NodeName);
    }

    // --- 3: ошибка docker → StopFailed + лог с причиной (не бросает); следующий
    // тик повторяет docker-stop и приводит к Stopped. ---
    [Fact]
    public async Task Tick_DockerStopFails_BecomesStopFailed_ThenNextTickRetriesAndStops()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeSelfStop();
        fake.Enqueue(Result.Failed(new ApplicationException("docker stop failed")));
        fake.Enqueue(Result.Success());
        var logger = new CapturingLogger<NodeStopProcess>();
        var process = new NodeStopProcess(fake, NodeName, logger: logger);
        process.RequestStop();

        var first = await process.TickAsync(ct);

        first.Should().Be(NodeStopState.StopFailed);
        process.State.Should().Be(NodeStopState.StopFailed);
        fake.Calls.Should().Be(1);
        logger.Entries.Should().Contain(e =>
            e.Level == LogLevel.Error && e.Message.Contains("docker stop failed"));

        var second = await process.TickAsync(ct);

        second.Should().Be(NodeStopState.Stopped);
        process.State.Should().Be(NodeStopState.Stopped);
        fake.Calls.Should().Be(2);
    }

    // --- 4: пока docker-stop выполняется — Stopping; параллельный тик не
    // дублирует вызов; завершение TCS приводит первый тик в Stopped. ---
    [Fact]
    public async Task Tick_WhileDockerStopInProgress_StateIsStopping_ConcurrentTickDoesNotDuplicate()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeSelfStop();
        var pending = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.Enqueue(pending.Task);
        var process = new NodeStopProcess(fake, NodeName);
        process.RequestStop();

        var first = process.TickAsync(ct); // не ждать
        await fake.FirstCall.Task.WaitAsync(WaitTimeout, ct);

        process.State.Should().Be(NodeStopState.Stopping);

        var second = await process.TickAsync(ct);

        second.Should().Be(NodeStopState.Stopping);
        process.State.Should().Be(NodeStopState.Stopping);
        fake.Calls.Should().Be(1);

        pending.SetResult(Result.Success());

        var firstState = await first.WaitAsync(WaitTimeout, ct);
        firstState.Should().Be(NodeStopState.Stopped);
        process.State.Should().Be(NodeStopState.Stopped);
        fake.Calls.Should().Be(1);
    }

    // --- 5: Running — тик ничего не делает, docker не вызывается. ---
    [Fact]
    public async Task Tick_Running_DoesNothing_NoDockerCall()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeSelfStop();
        var process = new NodeStopProcess(fake, NodeName);

        var state = await process.TickAsync(ct);

        state.Should().Be(NodeStopState.Running);
        process.State.Should().Be(NodeStopState.Running);
        fake.Calls.Should().Be(0);
    }

    // --- 6: Stopped терминален — повторный тик не делает второго docker-stop. ---
    [Fact]
    public async Task Tick_Stopped_DoesNothing_NoSecondDockerCall()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeSelfStop();
        fake.Enqueue(Result.Success());
        var process = new NodeStopProcess(fake, NodeName);
        process.RequestStop();
        (await process.TickAsync(ct)).Should().Be(NodeStopState.Stopped);

        var state = await process.TickAsync(ct);

        state.Should().Be(NodeStopState.Stopped);
        process.State.Should().Be(NodeStopState.Stopped);
        fake.Calls.Should().Be(1);
    }

    // --- 7: повторный RequestStop идемпотентен в любом состоянии; в Stopped
    // состояние не меняется и второй docker-stop не запускается. ---
    [Fact]
    public async Task RequestStop_Repeated_IsIdempotent_NoSecondDockerCall()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeSelfStop();
        fake.Enqueue(Result.Success());
        var process = new NodeStopProcess(fake, NodeName);

        process.RequestStop();
        process.RequestStop();
        process.State.Should().Be(NodeStopState.StopRequested);

        (await process.TickAsync(ct)).Should().Be(NodeStopState.Stopped);
        fake.Calls.Should().Be(1);

        process.RequestStop();
        process.State.Should().Be(NodeStopState.Stopped);

        (await process.TickAsync(ct)).Should().Be(NodeStopState.Stopped);
        fake.Calls.Should().Be(1);
    }

    // --- 8: RunAsync просыпается по RequestStop, останавливает один раз, уходит в
    // Stopped; отмена ct — штатное завершение без исключения и без лишних вызовов. ---
    [Fact]
    public async Task RunAsync_RequestStop_WakesLoop_StopsOnceAndBecomesStopped()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fake = new FakeSelfStop();
        fake.Enqueue(Result.Success());
        var process = new NodeStopProcess(
            fake, NodeName, tickInterval: () => TimeSpan.FromMilliseconds(20));

        var run = process.RunAsync(cts.Token);
        process.RequestStop();

        await fake.FirstCall.Task.WaitAsync(WaitTimeout, ct);
        await WaitStateAsync(process, NodeStopState.Stopped, WaitTimeout);
        fake.Calls.Should().Be(1);
        fake.LastNodeName.Should().Be(NodeName);

        cts.Cancel();
        await run.WaitAsync(WaitTimeout, ct);
        fake.Calls.Should().Be(1);
    }

    // --- 9: StopFailed в RunAsync → повтор docker-stop на следующем тике →
    // Stopped; лишних вызовов нет. ---
    [Fact]
    public async Task RunAsync_StopFailed_RetriesOnNextTick_BecomesStopped()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fake = new FakeSelfStop();
        fake.Enqueue(Result.Failed(new ApplicationException("docker stop failed")));
        fake.Enqueue(Result.Success());
        var process = new NodeStopProcess(
            fake, NodeName, tickInterval: () => TimeSpan.FromMilliseconds(20));

        var run = process.RunAsync(cts.Token);
        process.RequestStop();

        await fake.SecondCall.Task.WaitAsync(WaitTimeout, ct);
        await WaitStateAsync(process, NodeStopState.Stopped, WaitTimeout);
        fake.Calls.Should().Be(2);
        process.State.Should().Be(NodeStopState.Stopped);

        cts.Cancel();
        await run.WaitAsync(WaitTimeout, ct);
        fake.Calls.Should().Be(2);
    }

    // --- 10: отмена ct завершает RunAsync без исключения и не запускает docker-stop. ---
    [Fact]
    public async Task RunAsync_Cancelled_ExitsWithoutException_NoDockerCall()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fake = new FakeSelfStop();
        var process = new NodeStopProcess(
            fake, NodeName, tickInterval: () => TimeSpan.FromMilliseconds(20));

        var run = process.RunAsync(cts.Token);
        cts.Cancel();
        await run.WaitAsync(WaitTimeout, ct);

        process.State.Should().Be(NodeStopState.Running);
        fake.Calls.Should().Be(0);
    }
}
