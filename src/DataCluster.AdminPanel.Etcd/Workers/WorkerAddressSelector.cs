using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// Чистая функция отбора адресов живого воркера из ответа канала 1 для канала 2
/// (arch/adminpanel/processes/m-worker-address-failover.md §3): только ACTIVE,
/// абсолютный https-URL с непустым хостом, порядок по instance (Ordinal), без кэша и etcd.
/// </summary>
public sealed class WorkerAddressSelector
{
    public IReadOnlyList<ActiveWorkerAddress> Select(IEnumerable<WorkerAddressStatusItem> items)
        => items.Where(IsUsable)
            .OrderBy(item => item.Instance, StringComparer.Ordinal)
            .Select(item => new ActiveWorkerAddress(item.Instance, item.Address))
            .ToList();

    public ActiveWorkerAddress? FirstOrDefault(IEnumerable<WorkerAddressStatusItem> items)
        => Select(items).FirstOrDefault();

    private static bool IsUsable(WorkerAddressStatusItem item)
        => item.Status == WorkerAddressStatus.Active
            && Uri.TryCreate(item.Address, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrEmpty(uri.Host);
}
