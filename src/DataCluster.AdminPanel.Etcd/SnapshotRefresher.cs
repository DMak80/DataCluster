using System.Diagnostics;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>
/// Единственный писатель снапшота etcd-домена (arch/adminpanel/02-etcd-contract.md §5):
/// тик RefreshIntervalSeconds читает наблюдаемые префиксы, при изменении пересобирает
/// снапшот и алерты, при полном совпадении обновляет только штампы свежести.
/// Отказ тика не затирает прежние данные, только EtcdStatus и счётчик отказов.
/// </summary>
public sealed class SnapshotRefresher(
    IAdminPanelDataGateway data,
    IAlertEngine alertEngine,
    ISnapshotStore store,
    IEtcdNodeHealthStore healthStore,
    IDiscoveryStore discovery,
    IOptions<EtcdOptions> options,
    TimeProvider time,
    ILogger<SnapshotRefresher> logger,
    IChannel1WorkerClient? channel1 = null,
    WorkerAddressSelector? selector = null) : BackgroundService, IHealthCheckService
{
    private string? _activeEndpoint;
    private bool _inited;
    private bool _working;
    private Result _statusError = Result.Success();
    private Dictionary<string, IReadOnlyList<PanelKey>>? _lastRead;
    private IReadOnlyList<KeyParseError>? _lastKeyErrors;
    private (ulong Id, string? Name, string PeerUrls, string ClientUrls, bool IsLearner)[]? _lastMemberFacts;
    private IReadOnlyList<PanelAlarm>? _lastAlarms;
    private (string Url, bool Reachable, string? Version, ulong? LeaderMemberId, ulong? RaftTerm, string Errors)[]? _lastStatusFacts;

    public bool Inited => _inited;

    public bool Working => _working;

    public Result StatusError => _statusError;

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

    /// <summary>Ядро одного тика — публично для unit/integration-тестов.</summary>
    public async Task<Result> RefreshOnceAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var discovered = discovery.Current;
        var previous = store.Current;

        var started = Stopwatch.GetTimestamp();
        var maintenance = await data.ReadMaintenanceAsync(ct);
        var latencyMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (!maintenance.IsSuccess)
            return FailTick(previous, [], now, "EtcdNode cluster maintenance API unavailable", discovered);
        var statuses = maintenance.Value.Select(m => ToEndpoint(m, latencyMs)).ToArray();
        var alive = statuses.Where(s => s.Reachable).ToArray();
        if (alive.Length == 0)
            return FailTick(previous, statuses, now, "no alive etcd endpoints", discovered);

        var active = alive.FirstOrDefault(e => e.Url == _activeEndpoint) ?? alive[0];
        _activeEndpoint = active.Url;

        var keysTask = data.ReadKeysAsync(PanelKeyPrefixes.All, ct);
        var membersTask = data.ReadMembersAsync(ct);
        var alarmsTask = data.ReadAlarmsAsync(ct);
        await Task.WhenAll(keysTask, membersTask, alarmsTask);
        var keys = await keysTask;
        var members = await membersTask;
        var alarms = await alarmsTask;

        if (!keys.IsSuccess)
            return FailTick(previous, statuses, now,
                "EtcdNode keys API read failed: " + keys.Error!.Message, discovered);

        // Адреса s3worker берутся только из канала 1 до ветки TickUnchanged:
        // отказ канала 1 не обнуляет прежние адреса и не поднимает critical-алерт.
        IReadOnlyList<ActiveWorkerAddress> s3WorkerActiveAddresses = previous?.S3WorkerActiveAddresses ?? [];
        var s3WorkerAddressesKnown = previous?.S3WorkerAddressesKnown ?? false;
        if (channel1 is not null && selector is not null)
        {
            try
            {
                var workers = await channel1.GetWorkersAsync("s3worker", ct);
                s3WorkerActiveAddresses = selector.Select(workers);
                s3WorkerAddressesKnown = true;
            }
            catch (Exception e) when (e is Channel1AgentException
                or Channel1ResponseFormatException
                or WorkerApiUnavailableException)
            {
                // Тело ответа и секреты не логируются (arch/adminpanel/processes/m-worker-address-failover.md).
                s3WorkerActiveAddresses = previous?.S3WorkerActiveAddresses ?? [];
                s3WorkerAddressesKnown = previous?.S3WorkerAddressesKnown ?? false;
                logger.LogWarning("AdminPanel:Etcd:S3Worker channel 1 unavailable; keeping previous addresses");
            }
        }

        IReadOnlyList<PanelMember> appliedMembers = members.IsSuccess ? members.Value : [];
        IReadOnlyList<PanelAlarm> appliedAlarms = alarms.IsSuccess ? alarms.Value : [];

        var quorumSuspected = alive.All(a => a.LeaderMemberId is not > 0 || a.RaftTerm is not > 0)
            || alive.Any(a => a.Errors.Any(IsRaftError));

        var metaErrors = new List<string>();
        if (!members.IsSuccess)
            metaErrors.Add("cluster/members: " + members.Error!.Message);
        if (!alarms.IsSuccess)
            metaErrors.Add("cluster/alarms: " + alarms.Error!.Message);
        EtcdEndpoint[] patchedStatuses = statuses;
        if (metaErrors.Count > 0)
        {
            patchedStatuses = [.. statuses.Select(s => s.Url == active.Url
                ? s with { Errors = [.. s.Errors, .. metaErrors] }
                : s)];
        }

        var etcd = new EtcdStatus(
            true,
            patchedStatuses,
            appliedMembers,
            appliedAlarms,
            active.Url,
            quorumSuspected,
            now,
            0);

        var items = keys.Value.Items;
        var configItems = Prefix(items, "/etcd/config");
        var nodeItems = Prefix(items, "/etcd/nodes/");
        var snapshotItems = Prefix(items, "/etcd/snapshots");
        var s3Items = Prefix(items, "/s3/clusters/");
        var serverCertItems = Prefix(items, "/workers/api_tls/etcdnode");
        var nodeServerCertItems = Prefix(items, "/workers/api_tls/servers/etcdnode/");
        var clientItems = Prefix(items, "/workers/api_tls/clients/");
        var serviceItems = Prefix(items, "/settings/services/");
        var reads = new (string Prefix, IReadOnlyList<PanelKey> Items)[]
        {
            ("/etcd/config", configItems),
            ("/etcd/nodes/", nodeItems),
            ("/etcd/snapshots", snapshotItems),
            ("/s3/clusters/", s3Items),
            ("/workers/api_tls/etcdnode", serverCertItems),
            ("/workers/api_tls/servers/etcdnode/", nodeServerCertItems),
            ("/workers/api_tls/clients/", clientItems),
            ("/settings/services/", serviceItems),
        };

        if (previous is { } lastApplied && TickUnchanged(reads, appliedMembers, appliedAlarms, statuses, keys.Value.Errors))
        {
            // KV не изменились: данные не пересобираются, но независимый health-поллер
            // и алерты отражают свежие runtime-факты.
            var refreshed = lastApplied with
            {
                BuiltAtUtc = now,
                EtcdStatus = etcd,
                WorkerEndpoints = discovered,
                WorkerHealth = LiveHealth(discovered, healthStore.Current),
                S3WorkerActiveAddresses = s3WorkerActiveAddresses,
                S3WorkerAddressesKnown = s3WorkerAddressesKnown,
            };
            store.Replace(refreshed with
            {
                Alerts = alertEngine.Evaluate(refreshed, previous, now, EffectiveIntervalSeconds()),
            });
            return Finish(Result.Success(), working: true);
        }

        var configKv = configItems.FirstOrDefault(k => k.Key == "/etcd/config");
        var (domain, domainErrors) = EtcdDomainParser.Parse(configKv, nodeItems);
        var (export, exportErrors) = EtcdSnapshotsParser.Parse(
            snapshotItems.FirstOrDefault(k => k.Key == "/etcd/snapshots"));
        var serverCertKv = serverCertItems.FirstOrDefault(k => k.Key == "/workers/api_tls/etcdnode");
        var serverCertParsed = WorkerCertParser.Parse("/workers/api_tls/etcdnode", serverCertKv, extractClientCa: true);
        var servicesParsed = ServicesParser.Parse(serviceItems);

        var certs = new List<WorkerCertEntry>();
        if (serverCertParsed.Cert is { } serverCertValue)
            certs.Add(new("etcdnode", serverCertValue, serverCertParsed.RawData));
        var certErrors = new List<KeyParseError>();
        if (serverCertParsed.Error is { } serverError)
            certErrors.Add(serverError);
        // Метаданные индивидуальных сертов managed-узлов: ключ /workers/api_tls/servers/etcdnode/<name>
        foreach (var kv in nodeServerCertItems)
        {
            var parsed = WorkerCertParser.Parse(kv.Key, kv);
            if (parsed.Cert is { } cert)
                certs.Add(new(kv.Key["/workers/api_tls/servers/etcdnode/".Length..], cert, parsed.RawData));
            if (parsed.Error is { } error)
                certErrors.Add(error);
        }
        foreach (var kv in clientItems)
        {
            var name = kv.Key[(kv.Key.LastIndexOf('/') + 1)..];
            var parsed = WorkerCertParser.Parse(kv.Key, kv);
            if (parsed.Cert is { } cert)
                certs.Add(new(name, cert, parsed.RawData));
            if (parsed.Error is { } error)
                certErrors.Add(error);
        }

        var parseErrors = new List<KeyParseError>();
        parseErrors.AddRange(keys.Value.Errors);
        parseErrors.AddRange(domainErrors);
        parseErrors.AddRange(exportErrors);
        parseErrors.AddRange(servicesParsed.Errors);
        parseErrors.AddRange(certErrors);
        var s3Projection = S3ProjectionParser.Parse(s3Items);
        parseErrors.AddRange(s3Projection.Errors);

        var built = SnapshotBuilder.Build(
            now,
            etcd,
            domain,
            export,
            certs,
            servicesParsed.ApiClientServices,
            serverCertParsed.ClientCaPem,
            discovered,
            LiveHealth(discovered, healthStore.Current),
            s3Projection.Clusters,
            s3WorkerActiveAddresses,
            s3WorkerAddressesKnown,
            parseErrors);
        store.Replace(built with
        {
            Alerts = alertEngine.Evaluate(built, previous, now, EffectiveIntervalSeconds()),
        });
        RememberTick(reads, appliedMembers, appliedAlarms, statuses, keys.Value.Errors);
        return Finish(Result.Success(), working: true);
    }

    private static IReadOnlyList<PanelKey> Prefix(IReadOnlyList<PanelKey> items, string prefix)
        => [.. items.Where(k => k.Key.StartsWith(prefix, StringComparison.Ordinal))];

    private static EtcdEndpoint ToEndpoint(MaintenanceMember m, double latencyMs)
        => m.Reachable
            ? new EtcdEndpoint(
                m.Endpoint,
                true,
                latencyMs,
                m.Version,
                m.DbSizeBytes,
                m.Leader ? m.Id : null,
                null,
                m.RaftTerm,
                m.Errors)
            : new EtcdEndpoint(m.Endpoint, false, null, null, null, null, null, null, m.Errors);

    private Result FailTick(
        EtcdSnapshot? previous,
        IReadOnlyList<EtcdEndpoint> statuses,
        DateTimeOffset now,
        string reason,
        IReadOnlyList<WorkerEndpoint> discovered)
    {
        var error = Result.Failed(new InvalidOperationException(reason));
        var etcd = new EtcdStatus(
            false,
            statuses,
            previous?.EtcdStatus.Members ?? [],
            previous?.EtcdStatus.Alarms ?? [],
            null,
            previous?.EtcdStatus.QuorumSuspected ?? false,
            now,
            (previous?.EtcdStatus.ConsecutiveFailures ?? 0) + 1);
        var failed = new EtcdSnapshot(
            previous?.BuiltAtUtc ?? now,
            etcd,
            previous?.Domain,
            previous?.SnapshotExport,
            previous?.WorkerCerts ?? [],
            previous?.ApiClientServices ?? [],
            previous?.ServerClientCaPem,
            discovered,
            LiveHealth(discovered, healthStore.Current),
            [],
            previous?.ParseErrors ?? [],
            previous?.S3Clusters ?? [],
            previous?.S3WorkerActiveAddresses ?? [],
            previous?.S3WorkerAddressesKnown ?? false);
        store.Replace(failed with
        {
            Alerts = alertEngine.Evaluate(failed, previous, now, EffectiveIntervalSeconds()),
        });
        return Finish(error, working: false);
    }

    private Result Finish(Result status, bool working)
    {
        _inited = true;
        _working = working;
        _statusError = status;
        return status;
    }

    private void RememberTick(
        (string Prefix, IReadOnlyList<PanelKey> Items)[] reads,
        IReadOnlyList<PanelMember> members,
        IReadOnlyList<PanelAlarm> alarms,
        IReadOnlyList<EtcdEndpoint> statuses,
        IReadOnlyList<KeyParseError> keyErrors)
    {
        _lastRead = reads.ToDictionary(r => r.Prefix, r => r.Items);
        _lastKeyErrors = [.. keyErrors];
        _lastMemberFacts = members.Select(MemberFact).ToArray();
        _lastAlarms = alarms;
        _lastStatusFacts = statuses.Select(StatusFact).ToArray();
    }

    private static (string Url, bool Reachable, string? Version, ulong? LeaderMemberId, ulong? RaftTerm, string Errors) StatusFact(EtcdEndpoint e)
        => (e.Url, e.Reachable, e.Version, e.LeaderMemberId, e.RaftTerm, string.Join(";", e.Errors));

    private static (ulong Id, string? Name, string PeerUrls, string ClientUrls, bool IsLearner) MemberFact(PanelMember m)
        => (m.Id, m.Name, string.Join(",", m.PeerUrls), string.Join(",", m.ClientUrls), m.IsLearner);

    private bool TickUnchanged(
        (string Prefix, IReadOnlyList<PanelKey> Items)[] reads,
        IReadOnlyList<PanelMember> members,
        IReadOnlyList<PanelAlarm> alarms,
        IReadOnlyList<EtcdEndpoint> statuses,
        IReadOnlyList<KeyParseError> keyErrors)
    {
        if (_lastRead is null || _lastKeyErrors is null || _lastMemberFacts is null
            || _lastAlarms is null || _lastStatusFacts is null)
            return false;
        if (reads.Length != _lastRead.Count)
            return false;
        foreach (var (prefix, items) in reads)
            if (!_lastRead.TryGetValue(prefix, out var cached) || !cached.SequenceEqual(items))
                return false;
        return keyErrors.SequenceEqual(_lastKeyErrors)
            && members.Select(MemberFact).SequenceEqual(_lastMemberFacts)
            && alarms.SequenceEqual(_lastAlarms)
            && statuses.Select(StatusFact).SequenceEqual(_lastStatusFacts);
    }

    private static IReadOnlyList<WorkerHealth> LiveHealth(
        IReadOnlyList<WorkerEndpoint> endpoints, IReadOnlyList<WorkerHealth>? health)
    {
        var live = endpoints.Select(e => e.InstanceId).ToHashSet(StringComparer.Ordinal);
        return [.. (health ?? []).Where(h => live.Contains(h.InstanceId))];
    }

    private double EffectiveIntervalSeconds()
    {
        var seconds = options.Value.RefreshIntervalSeconds;
        return seconds > 0 ? seconds : 3;
    }

    private static bool IsRaftError(string message)
        => message.Contains("raft", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no leader", StringComparison.OrdinalIgnoreCase)
            || message.Contains("quorum", StringComparison.OrdinalIgnoreCase);
}
