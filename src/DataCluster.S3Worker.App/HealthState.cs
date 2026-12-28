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
    private IReadOnlyDictionary<string, string> _dockerHosts = new Dictionary<string, string>(StringComparer.Ordinal);
    private int _claimsActive;
    private int _claimsLost;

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

    // Факты последнего реконсиляционного тика: доступность хостов Docker
    // и владение пер-кластерными клэймами (08-operability.md §4).
    public void MarkDockerHosts(IReadOnlyDictionary<string, string> statuses)
    {
        lock (_sync)
            _dockerHosts = new Dictionary<string, string>(statuses, StringComparer.Ordinal);
    }

    public void MarkClaims(int active, int lost)
    {
        lock (_sync)
        {
            _claimsActive = active;
            _claimsLost = lost;
        }
    }

    public HealthSnapshot Snapshot()
    {
        lock (_sync)
        {
            var loopsAlive = _lastTick is { } tick
                && (clock.GetUtcNow() - tick).TotalSeconds <= LoopAliveMaxAgeSec;
            var leaderOk = _lastDecision != LeaderDecision.Unavailable;
            var hostsOk = _dockerHosts.Count > 0 && _dockerHosts.Values.All(status => status == "OK");
            var hostDetail = _dockerHosts.Count == 0
                ? "no docker hosts configured"
                : string.Join(",", _dockerHosts.Where(kv => kv.Value != "OK").Select(kv => kv.Key));
            var sections = new Dictionary<string, HealthSection>(StringComparer.Ordinal)
            {
                ["api-s3worker"] = new HealthSection(_apiAvailable ? "OK" : "Degraded", _detail),
                ["mtls"] = new HealthSection(_mtlsReady ? "OK" : "Degraded"),
                ["leader"] = new HealthSection(leaderOk ? "OK" : "Degraded", _lastDecision.ToString()),
                ["loops-alive"] = new HealthSection(loopsAlive ? "OK" : "Degraded"),
                ["docker-hosts"] = new HealthSection(hostsOk ? "OK" : "Degraded", hostDetail),
                ["claims"] = new HealthSection(
                    _claimsLost == 0 ? "OK" : "Degraded",
                    $"{_claimsActive} active, {_claimsLost} lost"),
            };
            var status = sections.Values.All(section => section.Status == "OK") ? "OK" : "Degraded";
            return new HealthSnapshot(status, sections);
        }
    }
}
