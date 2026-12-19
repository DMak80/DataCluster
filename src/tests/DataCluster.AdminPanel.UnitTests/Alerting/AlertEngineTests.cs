using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;

namespace DataCluster.AdminPanel.UnitTests;

public class AlertEngineTests
{
    private static readonly DateTimeOffset At = new(2026, 8, 22, 12, 0, 0, TimeSpan.Zero);

    private sealed class ConstRule(Alert alert) : IAlertRule
    {
        public string Kind => alert.Kind;
        public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context) => [alert];
    }

    private static Alert Make(string id, AlertSeverity severity, string kind, string target, long? since = null)
        => new(id, severity, kind, target, "msg", null, since, "hint", AlertRemedy.WorkerAuto, "action");

    [Fact]
    public void SortsSeverityDescending_ThenKindThenTarget()
    {
        var engine = new AlertEngine(
        [
            new ConstRule(Make("k1:x", AlertSeverity.Warning, "k1", "x")),
            new ConstRule(Make("k2:z", AlertSeverity.Critical, "k2", "z")),
            new ConstRule(Make("k3:y", AlertSeverity.Warning, "k3", "y")),
        ]);

        var alerts = engine.Evaluate(TestSnapshots.Healthy(At), null, At, 3);

        string.Join("|", alerts.Select(a => a.Id)).Should().Be("k2:z|k1:x|k3:y");
    }

    [Fact]
    public void SinceUnixCarriedFromPrevious_AndNewGetsNow()
    {
        var engine = new AlertEngine([new ConstRule(Make("k:t", AlertSeverity.Warning, "k", "t"))]);
        var previous = TestSnapshots.Healthy(At) with
        {
            Alerts = [Make("k:t", AlertSeverity.Warning, "k", "t", since: 1000)],
        };

        var carried = engine.Evaluate(TestSnapshots.Healthy(At), previous, At, 3);
        var fresh = engine.Evaluate(TestSnapshots.Healthy(At), TestSnapshots.Healthy(At), At, 3);

        carried.Single().SinceUnix.Should().Be(1000);
        fresh.Single().SinceUnix.Should().Be(At.ToUnixTimeSeconds());
    }
}
