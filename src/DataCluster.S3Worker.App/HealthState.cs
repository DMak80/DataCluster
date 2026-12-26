using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.App;

public sealed record HealthSection(string Status, string? Detail = null);

public sealed record HealthSnapshot(
    [property: System.Text.Json.Serialization.JsonPropertyName("status")] string Status,
    [property: System.Text.Json.Serialization.JsonPropertyName("sections")]
    IReadOnlyDictionary<string, HealthSection> Sections);

// Пассивное состояние /healthz (arch/s3worker/08-operability.md §4, Task 4):
// цикл пишет факты тика и лидерства, проба читает immutable-снимок. Сетевое
// исключение пробы не роняет /healthz — отдаётся 200 со статусом Degraded.
public sealed class HealthState(TimeProvider clock)
{
    public const int LoopAliveMaxAgeSec = 15;

    private readonly object _sync = new();
    private bool _mtlsReady;
    private bool _apiAvailable;
    private LeaderDecision _lastDecision = LeaderDecision.Unavailable;
    private DateTimeOffset? _lastTick;
    private string? _detail;

    public void MarkMtlsReady()
    {
        lock (_sync)
            _mtlsReady = true;
    }

    public void MarkFailure(string detail)
    {
        lock (_sync)
        {
            _lastTick = clock.GetUtcNow();
            _apiAvailable = false;
            _lastDecision = LeaderDecision.Unavailable;
            _detail = detail;
        }
    }

    public void MarkTick(LeaderDecision decision, bool heartbeatOk)
    {
        lock (_sync)
        {
            _lastTick = clock.GetUtcNow();
            _apiAvailable = decision != LeaderDecision.Unavailable && heartbeatOk;
            _lastDecision = decision;
            _detail = heartbeatOk ? null : "heartbeat failed";
        }
    }

    public HealthSnapshot Snapshot()
    {
        lock (_sync)
        {
            var loopsAlive = _lastTick is { } tick
                && (clock.GetUtcNow() - tick).TotalSeconds <= LoopAliveMaxAgeSec;
            var leaderOk = _lastDecision != LeaderDecision.Unavailable;
            var sections = new Dictionary<string, HealthSection>(StringComparer.Ordinal)
            {
                ["api-s3worker"] = new HealthSection(_apiAvailable ? "OK" : "Degraded", _detail),
                ["mtls"] = new HealthSection(_mtlsReady ? "OK" : "Degraded"),
                ["leader"] = new HealthSection(leaderOk ? "OK" : "Degraded", _lastDecision.ToString()),
                ["loops-alive"] = new HealthSection(loopsAlive ? "OK" : "Degraded"),
            };
            var status = sections.Values.All(section => section.Status == "OK") ? "OK" : "Degraded";
            return new HealthSnapshot(status, sections);
        }
    }
}
