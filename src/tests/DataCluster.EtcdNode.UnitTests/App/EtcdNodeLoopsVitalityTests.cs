using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.UnitTests.Fakes;

namespace DataCluster.EtcdNode.UnitTests.App;

// Витальность циклов объединённого агента (arch/etcdnode/08-operability.md §1/§4):
// keepalive + reconcile под watchdog; прогресс-отметка долгого health-ожидания
// провижининга держит reconcile живым.
public class EtcdNodeLoopsVitalityTests
{
    [Fact]
    public void Reconcile_Heartbeat_SeesProgressMarkInsideHealthWait()
    {
        // Детерминированное время: FakeTimeProvider двигается только Advance (N12).
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(now);
        var health = new HealthState(time);
        DataCluster.Shared.Core.Hosting.ILoopProgress progress = health;
        var vitality = new EtcdNodeLoopsVitality(new DataCluster.EtcdNode.App.EtcdNodeOptionsProvider(new EtcdNodeOptions()), health);
        health.MarkReconcileTick(ok: true, claimsHeld: 1);
        var tickMark = health.Snapshot().LastReconcileTick!.Value;
        time.Advance(TimeSpan.FromSeconds(5)); // долгий провижининг: время ушло вперёд тика

        progress.Mark();

        var heartbeat = vitality.Snapshot().First(h => h.Name == "reconcile");
        tickMark.Should().Be(now);
        heartbeat.LastActivityAt.Should().Be(now.AddSeconds(5));
        heartbeat.LastActivityAt.Should().BeAfter(tickMark, "progress mark is newer than the stale tick");
    }

    [Fact]
    public void Snapshot_ContainsKeepaliveAndReconcile_WithOwnWatchdogThreshold()
    {
        var health = new HealthState(TimeProvider.System);
        var vitality = new EtcdNodeLoopsVitality(new DataCluster.EtcdNode.App.EtcdNodeOptionsProvider(new EtcdNodeOptions()), health);
        var names = vitality.Snapshot().Select(h => h.Name).ToArray();
        names.Should().Equal("keepalive", "reconcile");
    }
}
