namespace DataCluster.AdminPanel.Core.Alerting;

/// <summary>Правило каталога алертов: один kind, чистая оценка снапшота.</summary>
public interface IAlertRule
{
    string Kind { get; }

    IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context);
}

/// <summary>Параметры оценки вне снапшота: прошлый снапшот, время и период тика.</summary>
public sealed record AlertContext(
    EtcdSnapshot? Previous,
    DateTimeOffset NowUtc,
    double RefreshIntervalSeconds);

/// <summary>Чистая функция Snapshot → Alert[] (правила + механика sinceUnix/сортировки).</summary>
public interface IAlertEngine
{
    IReadOnlyList<Alert> Evaluate(
        EtcdSnapshot snapshot,
        EtcdSnapshot? previous,
        DateTimeOffset nowUtc,
        double refreshIntervalSeconds);
}
