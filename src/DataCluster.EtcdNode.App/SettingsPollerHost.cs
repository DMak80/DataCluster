using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App;

/// <summary>Hosted-обёртка поллера /settings/** (arch/etcdnode/01-agent.md §3):
/// интервал — ScanIntervalSec, перечитывается из live-снапшота на каждом
/// тике (новых бюджетов нет); отказ прохода/невалидный набор — прежний
/// снапшот жив, повтор следующим интервалом.</summary>
internal sealed class SettingsPollerHost(
    IEtcdGateway gateway,
    EtcdNodeOptionsProvider provider,
    EtcdNodeSettingsApplier applier,
    ILogger<SettingsPollerHost> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var poller = new SettingsPoller(
            gateway, EtcdDomainKeys.LocalEndpoint,
            interval: TimeSpan.FromSeconds(Math.Max(1, provider.Current.Loops.ScanIntervalSec)),
            apply: applier.Apply,
            logger: logger,
            intervalProvider: () => TimeSpan.FromSeconds(
                Math.Max(1, provider.Current.Loops.ScanIntervalSec)));
        await poller.RunAsync(stoppingToken);
    }
}
