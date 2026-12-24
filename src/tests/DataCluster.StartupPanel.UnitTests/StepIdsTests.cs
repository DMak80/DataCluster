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

/// <summary>Ручной TimeProvider для дедлайнов без реальных ожиданий.</summary>
public sealed class TestTimeProvider : TimeProvider
{
    private long _ticks = DateTimeOffset.UnixEpoch.UtcTicks;

    public DateTimeOffset Now
    {
        get => new(Volatile.Read(ref _ticks), TimeSpan.Zero);
        set => Volatile.Write(ref _ticks, value.UtcTicks);
    }

    public override DateTimeOffset GetUtcNow() => new(Volatile.Read(ref _ticks), TimeSpan.Zero);
}
