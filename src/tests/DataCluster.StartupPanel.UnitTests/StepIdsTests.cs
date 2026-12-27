// Порядок и заголовки 13 шагов канона старта
// (arch/startup-panel/03-startup-process.md §3).
public class StepIdsTests
{
    [Fact]
    public void All_MatchesThirteenStepCanon()
    {
        StepIds.All.Should().Equal([
            StepIds.DockerCheck, StepIds.AlreadyRunning, StepIds.CleanupRepeat,
            StepIds.Network, StepIds.TlsSettings, StepIds.SeedCreate,
            StepIds.EtcdPassword, StepIds.EtcdInit, StepIds.ManagedNodes, StepIds.PanelReady,
            StepIds.SeedExit, StepIds.SeedRemove, StepIds.Verify,
        ]);
        StepIds.Title(StepIds.PanelReady).Should().Be("Готовность adminpanel");
        StepIds.Title(StepIds.EtcdPassword).Should().Be("Передача пароля etcd");
    }

    [Fact]
    public void Titles_AreHumanReadable()
    {
        foreach (var id in StepIds.All)
            StepIds.Title(id).Should().NotBe(id, "у каждого канонического шага есть человеческое название");
    }
}

/// <summary>Ручной TimeProvider для дедлайнов и опросов без реальных ожиданий:
/// виртуальный таймер сдвигает часы на интервал ожидания и завершает его сразу.</summary>
public sealed class TestTimeProvider : TimeProvider
{
    private long _ticks = DateTimeOffset.UnixEpoch.UtcTicks;

    public DateTimeOffset Now
    {
        get => new(Volatile.Read(ref _ticks), TimeSpan.Zero);
        set => Volatile.Write(ref _ticks, value.UtcTicks);
    }

    public override DateTimeOffset GetUtcNow() => new(Volatile.Read(ref _ticks), TimeSpan.Zero);

    public override ITimer CreateTimer(
        TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new VirtualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    // Одноразовый виртуальный таймер: ожидание Task.Delay(poll, _timeProvider, ...)
    // продвигает тестовые часы ровно на poll и не спит в реальном времени.
    private sealed class VirtualTimer(TestTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private bool _disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == Timeout.InfiniteTimeSpan)
                return true;
            if (dueTime < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(dueTime));
            if (period != Timeout.InfiniteTimeSpan && period <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(period));
            if (Volatile.Read(ref _disposed))
                return false;

            owner.Now = owner.Now.Add(dueTime);
            ThreadPool.UnsafeQueueUserWorkItem(
                static s => s.Callback(s.State), (Callback: callback, State: state), preferLocal: false);
            return true;
        }

        public void Dispose() => Volatile.Write(ref _disposed, true);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
