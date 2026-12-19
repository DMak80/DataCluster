namespace DataCluster.AdminPanel.Core.Alerting;

/// <summary>
/// Прогон правил → sinceUnix из прошлого снапшота → детерминированная
/// сортировка severity ↓, kind, target (Ordinal).
/// </summary>
public sealed class AlertEngine : IAlertEngine
{
    private static readonly IComparer<AlertSeverity> SeverityDescending =
        Comparer<AlertSeverity>.Create((x, y) => y.CompareTo(x));

    private readonly IReadOnlyList<IAlertRule> _rules;

    public AlertEngine(IEnumerable<IAlertRule> rules) => _rules = [.. rules];

    public IReadOnlyList<Alert> Evaluate(
        EtcdSnapshot snapshot,
        EtcdSnapshot? previous,
        DateTimeOffset nowUtc,
        double refreshIntervalSeconds)
    {
        var context = new AlertContext(previous, nowUtc, refreshIntervalSeconds);
        var nowUnix = nowUtc.ToUnixTimeSeconds();
        return
        [
            .. _rules
               .SelectMany(r => r.Evaluate(snapshot, context))
               .Select(a => a with { SinceUnix = ResolveSince(a, previous, nowUnix) })
               .OrderBy(a => a.Severity, SeverityDescending)
               .ThenBy(a => a.Kind, StringComparer.Ordinal)
               .ThenBy(a => a.Target, StringComparer.Ordinal),
        ];
    }

    private static long? ResolveSince(Alert alert, EtcdSnapshot? previous, long nowUnix)
    {
        if (previous is null)
            return null;
        var before = previous.Alerts.FirstOrDefault(a => a.Id == alert.Id);
        return before is null ? nowUnix : before.SinceUnix;
    }
}
