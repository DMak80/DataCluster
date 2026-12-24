using System.Diagnostics;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>
/// Фоновый тик настроек панели (AdminPanel:Etcd:RefreshIntervalSeconds)
/// читает через API EtcdNode (`POST /api/admin-panel/keys`) только
/// `/settings/docker/network`; при отказе API прежний снапшот сохраняется;
/// хэш и TLS-материал — из env.
/// </summary>
public sealed class PanelSettingsRefresher(
    IAdminPanelDataGateway data,
    PanelSettingsStore store,
    IOptions<EtcdOptions> options,
    ILogger<PanelSettingsRefresher> logger) : BackgroundService
{
    private const string NetworkKey = "/settings/docker/network";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = options.Value.RefreshIntervalSeconds;
        if (seconds <= 0)
        {
            logger.LogWarning("AdminPanel:Etcd:RefreshIntervalSeconds <= 0 — using 3 s");
            seconds = 3;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        do
        {
            await RefreshOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<Result> RefreshOnceAsync(CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var read = await data.ReadKeysAsync([NetworkKey], ct);
        if (!read.IsSuccess)
        {
            logger.LogWarning("panel settings tick failed: {Reason}", read.Error!.Message);
            return Result.Failed(read.Error!);
        }

        var (snapshot, _) = PanelSettingsParser.Parse(
            read.Value.Items.FirstOrDefault(k => k.Key == NetworkKey));
        store.Replace(snapshot);
        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed > TimeSpan.FromSeconds(60))
            logger.LogWarning("[PHASE] adminpanel settings tick took {Seconds:F0} s", elapsed.TotalSeconds);
        return Result.Success();
    }
}
