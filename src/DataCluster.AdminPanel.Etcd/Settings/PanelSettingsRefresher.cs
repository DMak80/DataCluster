using System.Diagnostics;
using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>
/// Фоновый тик настроек панели (AdminPanel:Etcd:RefreshIntervalSeconds): читает
/// только auth/HTTPS/собственный mTLS-серт. При отказе etcd прежний снапшот
/// настроек сохраняется; записей в etcd нет.
/// </summary>
public sealed class PanelSettingsRefresher(
    IEtcdGateway gateway,
    PanelSettingsStore store,
    IOptions<EtcdOptions> options,
    ILogger<PanelSettingsRefresher> logger) : BackgroundService
{
    private const string NetworkKey = "/settings/docker/network";
    private const string PasswordHashKey = "/settings/adminpanel/auth/passwordHash";
    private const string PanelCertKey = "/settings/adminpanel/tls/cert";
    private const string PanelKeyKey = "/settings/adminpanel/tls/key";
    private const string OwnClientKey = "/workers/api_tls/clients/adminpanel";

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
        var endpoints = options.Value.Endpoints
            .Where(IsValidEndpoint)
            .ToArray();
        if (endpoints.Length == 0)
            return Result.Failed(new EtcdUnreachableException("AdminPanel:Etcd:Endpoints is not set or invalid"));

        var started = Stopwatch.GetTimestamp();
        var network = await ReadAsync(endpoints, NetworkKey, ct);
        var hash = await ReadAsync(endpoints, PasswordHashKey, ct);
        var cert = await ReadAsync(endpoints, PanelCertKey, ct);
        var key = await ReadAsync(endpoints, PanelKeyKey, ct);
        var own = await ReadAsync(endpoints, OwnClientKey, ct);
        var error = new[] { network.Error, hash.Error, cert.Error, key.Error, own.Error }
            .FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            logger.LogWarning("panel settings tick failed: {Reason}", error.Message);
            return Result.Failed(error);
        }

        var (snapshot, _) = PanelSettingsParser.Parse(
            network.Value, hash.Value, cert.Value, key.Value, own.Value);
        store.Replace(snapshot);
        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed > TimeSpan.FromSeconds(60))
            logger.LogWarning("[PHASE] adminpanel settings tick took {Seconds:F0} s", elapsed.TotalSeconds);
        return Result.Success();
    }

    private Task<Result<Kv?>> ReadAsync(string[] endpoints, string key, CancellationToken ct)
        => EtcdEndpointFailover.CallAsync(endpoints, (ep, token) => gateway.GetAsync(ep, key, token), ct);

    private static bool IsValidEndpoint(string endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && !string.IsNullOrEmpty(uri.Host);
}
