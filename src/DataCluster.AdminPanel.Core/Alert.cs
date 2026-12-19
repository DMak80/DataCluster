namespace DataCluster.AdminPanel.Core;

/// <summary>Важность алерта каталога arch/adminpanel/03-panels.md §4.</summary>
public enum AlertSeverity
{
    Info,
    Warning,
    Critical,
}

/// <summary>Кто обязан действовать для закрытия алерта.</summary>
public enum AlertRemedy
{
    /// <summary>Закроет автоматика контура.</summary>
    WorkerAuto,

    /// <summary>Оператор через API панели.</summary>
    OperatorApi,

    /// <summary>Оператор по runbook.</summary>
    OperatorRunbook,
}

/// <summary>Алерт с объяснением и движителем; Id — "kind:target", у мультиинстансных правил — "kind:target/&lt;instance&gt;".</summary>
public sealed record Alert(
    string Id,
    AlertSeverity Severity,
    string Kind,
    string Target,
    string Message,
    IReadOnlyDictionary<string, string>? Details,
    long? SinceUnix,
    string Hint,
    AlertRemedy Remedy,
    string RemedyText);
