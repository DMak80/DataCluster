using System.Collections.ObjectModel;

namespace DataCluster.AdminPanel.Core;

/// <summary>Реестр типов воркеров канала 1 (arch/etcdnode/processes/enums.md §9).</summary>
public static class WorkerTypes
{
    public static IReadOnlySet<string> Known { get; } =
        new ReadOnlySet<string>(new HashSet<string>(["etcdnode", "s3worker"], StringComparer.Ordinal));

    /// <summary>Типы воркеров, для которых выпускается серт на тип (процесс K).</summary>
    public static IReadOnlySet<string> ServerCertTypes { get; } =
        new ReadOnlySet<string>(new HashSet<string>(["s3worker"], StringComparer.Ordinal));
}

/// <summary>Статус воркера по давности координационной отметки (arch/etcdnode/processes/enums.md §10).</summary>
public enum WorkerAddressStatus
{
    Active,
    Stale,
    Unreachable,
}

/// <summary>Элемент ответа GET /api/admin-panel/workers/{type}.</summary>
public sealed record WorkerAddressStatusItem(
    string Instance, string Address, WorkerAddressStatus Status, bool Leader, long LastSeenUnix);

/// <summary>Ответ PUT /api/admin-panel/workers/{type}/count.</summary>
public sealed record WorkerCountInfo(string Type, long Count);

/// <summary>По-контейнерный факт ответа POST/GET /api/admin-panel/workers/{type}/server-cert.</summary>
public sealed record WorkerServerCertItem(string Instance, bool Generated, long? UpdatedUnix);

/// <summary>Ответ POST/GET /api/admin-panel/workers/{type}/server-cert (только факты, без ключей).</summary>
public sealed record WorkerServerCertBatch(
    string Type, bool Generated, IReadOnlyList<WorkerServerCertItem> Items);

/// <summary>Адрес активного воркера для канала 2 (failover по порядку Ordinal).</summary>
public sealed record ActiveWorkerAddress(string Instance, string Address);
