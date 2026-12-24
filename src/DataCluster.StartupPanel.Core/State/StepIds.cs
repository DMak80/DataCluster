namespace DataCluster.StartupPanel.Core.State;

/// <summary>Идентификаторы 13 шагов старта в каноническом порядке
/// (arch/startup-panel/03-startup-process.md §3).</summary>
public static class StepIds
{
    public const string DockerCheck = "docker-check";
    public const string AlreadyRunning = "already-running";
    public const string CleanupRepeat = "cleanup-repeat";
    public const string Network = "network";
    public const string TlsSettings = "tls-settings";
    public const string SeedCreate = "seed-create";
    public const string EtcdPassword = "etcd-password";
    public const string EtcdInit = "etcd-init";
    public const string ManagedNodes = "managed-nodes";
    public const string PanelReady = "panel-ready";
    public const string SeedExit = "seed-exit";
    public const string SeedRemove = "seed-remove";
    public const string Verify = "verify";

    /// <summary>Порядок канона README §3 — доска шагов строится в нём.</summary>
    public static readonly string[] All =
    [
        DockerCheck, AlreadyRunning, CleanupRepeat, Network, TlsSettings,
        SeedCreate, EtcdPassword, EtcdInit, ManagedNodes, PanelReady, SeedExit, SeedRemove, Verify,
    ];

    /// <summary>Человеческие названия шагов (UI).</summary>
    public static string Title(string id) => id switch
    {
        DockerCheck => "Проверка docker и образа",
        AlreadyRunning => "Проверка «уже запущено»",
        CleanupRepeat => "Очистка при повторе",
        Network => "Создание сети контура",
        TlsSettings => "TLS и настройки seed",
        SeedCreate => "Создание seed-контейнера",
        EtcdPassword => "Передача пароля etcd",
        EtcdInit => "Инициализация etcd",
        ManagedNodes => "Доводка managed-узлов",
        PanelReady => "Готовность adminpanel",
        SeedExit => "Вывод seed",
        SeedRemove => "Удаление seed-контейнера",
        Verify => "Проверка контура",
        _ => id,
    };
}
