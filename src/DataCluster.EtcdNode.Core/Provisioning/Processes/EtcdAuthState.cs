namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Состояния автомата аутентификации etcd
/// (arch/etcdnode/processes/enums.md §6; переходы — g-etcd-auth.md §2).
/// Только в памяти процесса (g §6): после рестарта контейнера состояние
/// вычисляется заново пробой AUTH_PROBE; в etcd новых ключей автомат не пишет.</summary>
public enum EtcdAuthState
{
    /// <summary>Старт агента, ожидание доступности локального etcd.</summary>
    EtcdStarting,

    /// <summary>Проба: range-запрос без кредов — определение состояния auth.</summary>
    AuthProbe,

    /// <summary>etcd доступен, auth выключен; свежий seed — до получения пароля;
    /// non-seed — до повторной пробы, обнаружившей включённый auth.</summary>
    EtcdAuthDisabled,

    /// <summary>etcd доступен, auth включён, пароля в памяти нет.</summary>
    EtcdAuthEnabled,

    /// <summary>Пароль получен, идёт проверка аутентифицированным запросом.</summary>
    EtcdAuthVerifying,

    /// <summary>Креды приняты, штатная работа.</summary>
    EtcdAuthenticated,

    /// <summary>etcd отверг пароль; нужен другой пароль/ожидание.</summary>
    EtcdAuthRejected,

    /// <summary>Seed читает member list ДО любых записей.</summary>
    MemberCheck,

    /// <summary>Seed создаёт учётку root/роль root и включает auth.</summary>
    BootstrapAuth,

    /// <summary>Seed пишет отсутствующие ключи после включения auth.</summary>
    BootstrapWrite,

    /// <summary>Seed не первичный: штатная остановка без записей.</summary>
    GracefulStop,
}
