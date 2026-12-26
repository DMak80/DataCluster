using DataCluster.EtcdNode.Core.Docker.Drivers;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App;

/// <summary>Обёртка docker-транспорта, читающая настройки из снапшота
/// (arch/etcdnode/01-agent.md §3, 04-placement.md §2): live-изменение
/// docker-настроек (hosts, сеть, образ, TLS/SSH) применяется при СЛЕДУЮЩЕЙ
/// операции транспортировки — внутренний драйвер пересобирается, когда
/// сигнатура docker-настроек изменилась; текущая операция завершается на
/// прежних настройках.</summary>
internal sealed class SettingsAwareEtcdNodeDriver(
    EtcdNodeOptionsProvider provider,
    Func<DockerOptions, IEtcdNodeDriver> buildDriver,
    ILogger<SettingsAwareEtcdNodeDriver> logger) : IEtcdNodeDriver
{
    private readonly object _lock = new();
    private IEtcdNodeDriver? _inner;
    private string _signature = "";

    private IEtcdNodeDriver Inner
    {
        get
        {
            lock (_lock)
            {
                var signature = Signature(provider.Current.Docker);
                if (_inner is null || !string.Equals(signature, _signature, StringComparison.Ordinal))
                {
                    _inner = buildDriver(provider.Current.Docker);
                    _signature = signature;
                    logger.LogInformation("docker driver rebuilt from settings snapshot");
                }

                return _inner;
            }
        }
    }

    // Сигнатура docker-конфигурации: всё, от чего зависит построение драйвера.
    private static string Signature(DockerOptions d) => string.Join("|",
        d.Mode,
        d.SwarmManager ?? "",
        d.Network,
        d.Images.EtcdNode,
        string.Join(";", d.Hosts.Select(h => $"{h.Name}={h.Endpoint}")),
        d.Tls?.CaPem ?? d.Tls?.CaPath ?? "",
        d.Tls?.ClientCertPem ?? d.Tls?.ClientCertPath ?? "",
        d.Tls?.ClientKeyPem ?? d.Tls?.ClientKeyPath ?? "",
        d.Ssh?.KeyPem ?? d.Ssh?.KeyPath ?? "",
        d.Ssh?.FingerprintSha256 ?? "");

    public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
        => Inner.GetSwarmNodesAsync(ct);

    public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
        => Inner.EnsureNodeAsync(spec, ct);

    public Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
        => Inner.RemoveNodeAsync(nodeName, removeVolume, ct);

    public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
        => Inner.InspectNodeAsync(nodeName, ct);

    public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
        => Inner.ListNodeObjectsAsync(installationId, ct);

    public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
        => Inner.ListRunningNodeIdsAsync(installationId, ct);

    public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
        => Inner.StopSelfAsync(nodeName, ct);
}
