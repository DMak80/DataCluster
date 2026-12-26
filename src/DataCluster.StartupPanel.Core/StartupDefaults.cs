using DataCluster.Shared.Core.Docker;

namespace DataCluster.StartupPanel.Core;

/// <summary>Канонические дефолты настроек контура, передаваемые seed-контейнеру
/// env-переменными ETCDNODE_* (arch/startup-panel/README.md §2; значения 1:1 из
/// arch/etcdnode/00-etcd-contract.md §5). Полный перечень фиксируется юнит-тестом
/// (StartupParametersDefaultsTests) — дрейф от канона недопустим.
/// Пороги/циклы/слепки панелью НЕ редактируются (только админ-панель).</summary>
public static class StartupDefaults
{
    // ===== Транспорт (docker) =====

    /// <summary>/settings/mode.</summary>
    public const string Mode = "docker";

    /// <summary>Имя docker-хоста Plain-транспорта (/settings/docker/hosts/0/name).</summary>
    public const string PlainHostName = "local";

    /// <summary>Endpoint Engine API (/settings/docker/hosts/0/endpoint):
    /// доступ через bind docker.sock.</summary>
    public const string PlainHostEndpoint = "unix:///var/run/docker.sock";

    /// <summary>Образ узла (/settings/docker/image): дефолт dev либо тег из DC_IMAGE_TAG.</summary>
    public static string Image => BranchImageName.For("datacluster/etcdnode");

    /// <summary>Передаётся в env seed-контейнера панелью старта.</summary>
    public static string ImageTag => BranchImageName.Tag;

    // ===== Пороги (thresholds) =====

    /// <summary>Бюджет запуска managed-узла; также дедлайн ожиданий панели
    /// (arch/startup-panel/03-startup-process.md).</summary>
    public const int ThresholdsNodeBootSec = 100;

    /// <summary>Сколько узел недоступен, чтобы считаться мёртвым.</summary>
    public const int ThresholdsNodeDeadSec = 300;

    /// <summary>Интервал health-проб managed-узлов.</summary>
    public const int ThresholdsHealthIntervalSec = 15;

    // ===== Циклы (loops) =====

    /// <summary>Тик лидера; также интервал опроса docker-фактов панелью.</summary>
    public const int LoopsScanIntervalSec = 5;

    /// <summary>Продление lease своих ключей.</summary>
    public const int LoopsKeepaliveSec = 5;

    /// <summary>Сторож циклов: включён.</summary>
    public const bool LoopsWatchdogEnabled = true;

    /// <summary>Сторож циклов: множитель окна зависания.</summary>
    public const int LoopsWatchdogMultiplier = 2;

    /// <summary>Сторож циклов: интервал проверки.</summary>
    public const int LoopsWatchdogCheckIntervalSec = 15;

    // ===== Слепки (snapshots) =====

    /// <summary>Плановый интервал DR-слепков.</summary>
    public const int SnapshotsIntervalMin = 60;

    /// <summary>Минимальный интервал между слепками.</summary>
    public const int SnapshotsMinIntervalSec = 5;

    /// <summary>Повтор после неудачной выгрузки.</summary>
    public const int SnapshotsRetryIntervalSec = 300;

    /// <summary>Таймаут операций S3 при выгрузке.</summary>
    public const int SnapshotsTimeoutSec = 30;

    /// <summary>Локальных слепков в томе.</summary>
    public const int SnapshotsRetentionFiles = 3;

    /// <summary>Объектов слепков в S3.</summary>
    public const int SnapshotsRetentionObjects = 3;

    /// <summary>Интервал обслуживания etcd (compact + defrag).</summary>
    public const int SnapshotsMaintenanceIntervalMin = 60;
}
