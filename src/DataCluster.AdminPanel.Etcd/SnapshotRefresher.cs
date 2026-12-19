using System.Diagnostics;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.HealthChecks;
using DataCluster.Shared.Etcd.Client;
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
    IEtcdGateway gateway,
    IAlertEngine alertEngine,
    ISnapshotStore store,
    IEtcdNodeHealthStore healthStore,
    IOptions<EtcdOptions> options,
    TimeProvider time,
    ILogger<SnapshotRefresher> logger) : BackgroundService, IHealthCheckService
{
    private string? _activeEndpoint;
    private bool _inited;
    private bool _working;
    private Result _statusError = Result.Success();
    private bool _endpointsWarned;
    private Dictionary<string, IReadOnlyList<Kv>>? _lastRead;
    private (ulong Id, string? Name, string PeerUrls, string ClientUrls, bool IsLearner)[]? _lastMemberFacts;
    private IReadOnlyList<EtcdAlarm>? _lastAlarms;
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
        var endpoints = options.Value.Endpoints.Where(IsValidEndpoint).ToArray();
        if (!_endpointsWarned && endpoints.Length == 0)
        {
            logger.LogWarning("AdminPanel:Etcd:Endpoints is not set or invalid — etcd data unavailable");
            _endpointsWarned = true;
        }

        var now = time.GetUtcNow();
        var previous = store.Current;
        if (endpoints.Length == 0)
            return FailTick(previous, [], now, "AdminPanel:Etcd:Endpoints is not set or invalid");

        var statuses = await Task.WhenAll(endpoints.Select(e => StatusOfAsync(e, ct)));
        var alive = statuses.Where(s => s.Reachable).ToArray();
        if (alive.Length == 0)
            return FailTick(previous, statuses, now, "no alive etcd endpoints");

        var active = alive.FirstOrDefault(e => e.Url == _activeEndpoint) ?? alive[0];
        _activeEndpoint = active.Url;
        var aliveUrls = alive.Select(e => e.Url).ToArray();

        var configTask = ReadPrefixAsync(aliveUrls, active.Url, "/etcd/config", ct);
        var nodesTask = ReadPrefixAsync(aliveUrls, active.Url, "/etcd/nodes/", ct);
        var snapshotsTask = ReadPrefixAsync(aliveUrls, active.Url, "/etcd/snapshots", ct);
        var apiTask = ReadPrefixAsync(aliveUrls, active.Url, "/etcd/api/", ct);
        var serverCertTask = ReadPrefixAsync(aliveUrls, active.Url, "/workers/api_tls/etcdnode", ct);
        var clientsTask = ReadPrefixAsync(aliveUrls, active.Url, "/workers/api_tls/clients/", ct);
        var servicesTask = ReadPrefixAsync(aliveUrls, active.Url, "/settings/services/", ct);
        var membersTask = WithFailoverAsync(aliveUrls, active.Url, (ep, t) => gateway.MemberListAsync(ep, t), ct);
        var alarmsTask = WithFailoverAsync(aliveUrls, active.Url, (ep, t) => gateway.AlarmAsync(ep, t), ct);

        var config = await configTask;
        var nodes = await nodesTask;
        var snapshots = await snapshotsTask;
        var api = await apiTask;
        var serverCert = await serverCertTask;
        var clients = await clientsTask;
        var services = await servicesTask;
        var members = await membersTask;
        var alarms = await alarmsTask;

        if (!config.IsSuccess || !nodes.IsSuccess || !snapshots.IsSuccess || !api.IsSuccess
            || !serverCert.IsSuccess || !clients.IsSuccess || !services.IsSuccess)
            return FailTick(previous, statuses, now, "etcd KV reads failed");

        var reads = new (string Prefix, IReadOnlyList<Kv> Items)[]
        {
            ("/etcd/config", config.Value),
            ("/etcd/nodes/", nodes.Value),
            ("/etcd/snapshots", snapshots.Value),
            ("/etcd/api/", api.Value),
            ("/workers/api_tls/etcdnode", serverCert.Value),
            ("/workers/api_tls/clients/", clients.Value),
            ("/settings/services/", services.Value),
        };
        IReadOnlyList<EtcdMember> appliedMembers = members.IsSuccess ? members.Value : [];
        IReadOnlyList<EtcdAlarm> appliedAlarms = alarms.IsSuccess ? alarms.Value : [];

        var quorumSuspected = alive.All(a => a.LeaderMemberId is not > 0 || a.RaftTerm is not > 0)
            || alive.Any(a => a.Errors.Any(IsRaftError));

        var metaErrors = new List<string>();
        if (!members.IsSuccess)
            metaErrors.Add("member/list: " + members.Error!.Message);
        if (!alarms.IsSuccess)
            metaErrors.Add("alarm: " + alarms.Error!.Message);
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

        if (previous is { } lastApplied && TickUnchanged(reads, appliedMembers, appliedAlarms, statuses))
        {
            // KV не изменились: данные не пересобираются, но независимый health-поллер
            // и алерты отражают свежие runtime-факты.
            var refreshed = lastApplied with
            {
                BuiltAtUtc = now,
                EtcdStatus = etcd,
                WorkerHealth = LiveHealth(lastApplied.WorkerEndpoints, healthStore.Current),
            };
            store.Replace(refreshed with
            {
                Alerts = alertEngine.Evaluate(refreshed, previous, now, EffectiveIntervalSeconds()),
            });
            return Finish(Result.Success(), working: true);
        }

        var configKv = config.Value.FirstOrDefault(k => k.Key == "/etcd/config");
        var (domain, domainErrors) = EtcdDomainParser.Parse(configKv, nodes.Value);
        var (export, exportErrors) = EtcdSnapshotsParser.Parse(
            snapshots.Value.FirstOrDefault(k => k.Key == "/etcd/snapshots"));
        var apiParsed = WorkerEndpointsParser.Parse(api.Value);
        var serverCertKv = serverCert.Value.FirstOrDefault(k => k.Key == "/workers/api_tls/etcdnode");
        var serverCertParsed = WorkerCertParser.Parse("/workers/api_tls/etcdnode", serverCertKv, extractClientCa: true);
        var servicesParsed = ServicesParser.Parse(services.Value);

        var certs = new List<WorkerCertEntry>();
        if (serverCertParsed.Cert is { } serverCertValue)
            certs.Add(new("etcdnode", serverCertValue, serverCertParsed.RawData));
        var certErrors = new List<KeyParseError>();
        if (serverCertParsed.Error is { } serverError)
            certErrors.Add(serverError);
        foreach (var kv in clients.Value)
        {
            var name = kv.Key[(kv.Key.LastIndexOf('/') + 1)..];
            var parsed = WorkerCertParser.Parse(kv.Key, kv);
            if (parsed.Cert is { } cert)
                certs.Add(new(name, cert, parsed.RawData));
            if (parsed.Error is { } error)
                certErrors.Add(error);
        }

        var parseErrors = new List<KeyParseError>();
        parseErrors.AddRange(domainErrors);
        parseErrors.AddRange(exportErrors);
        parseErrors.AddRange(apiParsed.Errors);
        parseErrors.AddRange(servicesParsed.Errors);
        parseErrors.AddRange(certErrors);

        var built = SnapshotBuilder.Build(
            now,
            etcd,
            domain,
            export,
            certs,
            servicesParsed.ApiClientServices,
            serverCertParsed.ClientCaPem,
            apiParsed.Endpoints,
            LiveHealth(apiParsed.Endpoints, healthStore.Current),
            parseErrors);
        store.Replace(built with
        {
            Alerts = alertEngine.Evaluate(built, previous, now, EffectiveIntervalSeconds()),
        });
        RememberTick(reads, appliedMembers, appliedAlarms, statuses);
        return Finish(Result.Success(), working: true);
    }

    private Task<Result<IReadOnlyList<Kv>>> ReadPrefixAsync(
        string[] aliveUrls, string activeUrl, string prefix, CancellationToken ct)
        => WithFailoverAsync(aliveUrls, activeUrl, (ep, token) => gateway.RangeAsync(ep, prefix, token), ct);

    private async Task<EtcdEndpoint> StatusOfAsync(string endpoint, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var result = await gateway.StatusAsync(endpoint, ct);
        var latencyMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return result.IsSuccess
            ? new EtcdEndpoint(endpoint, true, latencyMs, result.Value.Version, result.Value.DbSizeBytes,
                result.Value.LeaderMemberId, result.Value.RaftIndex, result.Value.RaftTerm, [])
            : new EtcdEndpoint(endpoint, false, null, null, null, null, null, null, [result.Error!.Message]);
    }

    private static async Task<Result<T>> WithFailoverAsync<T>(
        string[] aliveUrls,
        string activeUrl,
        Func<string, CancellationToken, Task<Result<T>>> call,
        CancellationToken ct)
    {
        var result = await EtcdEndpointFailover.CallAsync(
            aliveUrls, call, ct, Math.Max(Array.IndexOf(aliveUrls, activeUrl), 0));
        return result.IsSuccess
            ? result
            : Result<T>.Failed(new EtcdUnreachableException(
                $"all alive endpoints failed to answer: {result.Error!.Message}"));
    }

    private Result FailTick(
        EtcdSnapshot? previous,
        IReadOnlyList<EtcdEndpoint> statuses,
        DateTimeOffset now,
        string reason)
    {
        var error = Result.Failed(new EtcdUnreachableException(reason));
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
            previous?.WorkerEndpoints ?? [],
            LiveHealth(previous?.WorkerEndpoints ?? [], healthStore.Current),
            [],
            previous?.ParseErrors ?? []);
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
        (string Prefix, IReadOnlyList<Kv> Items)[] reads,
        IReadOnlyList<EtcdMember> members,
        IReadOnlyList<EtcdAlarm> alarms,
        IReadOnlyList<EtcdEndpoint> statuses)
    {
        _lastRead = reads.ToDictionary(r => r.Prefix, r => r.Items);
        _lastMemberFacts = members.Select(MemberFact).ToArray();
        _lastAlarms = alarms;
        _lastStatusFacts = statuses.Select(StatusFact).ToArray();
    }

    private static (string Url, bool Reachable, string? Version, ulong? LeaderMemberId, ulong? RaftTerm, string Errors) StatusFact(EtcdEndpoint e)
        => (e.Url, e.Reachable, e.Version, e.LeaderMemberId, e.RaftTerm, string.Join(";", e.Errors));

    private static (ulong Id, string? Name, string PeerUrls, string ClientUrls, bool IsLearner) MemberFact(EtcdMember m)
        => (m.Id, m.Name, string.Join(",", m.PeerUrls), string.Join(",", m.ClientUrls), m.IsLearner);

    private bool TickUnchanged(
        (string Prefix, IReadOnlyList<Kv> Items)[] reads,
        IReadOnlyList<EtcdMember> members,
        IReadOnlyList<EtcdAlarm> alarms,
        IReadOnlyList<EtcdEndpoint> statuses)
    {
        if (_lastRead is null || _lastMemberFacts is null || _lastAlarms is null || _lastStatusFacts is null)
            return false;
        if (reads.Length != _lastRead.Count)
            return false;
        foreach (var (prefix, items) in reads)
            if (!_lastRead.TryGetValue(prefix, out var cached) || !cached.SequenceEqual(items))
                return false;
        return members.Select(MemberFact).SequenceEqual(_lastMemberFacts)
            && alarms.SequenceEqual(_lastAlarms)
            && statuses.Select(StatusFact).SequenceEqual(_lastStatusFacts);
    }

    private static IReadOnlyList<WorkerHealth> LiveHealth(
        IReadOnlyList<WorkerEndpoint> endpoints, IReadOnlyList<WorkerHealth>? health)
    {
        var live = endpoints.Select(e => e.InstanceId).ToHashSet(StringComparer.Ordinal);
        return [.. (health ?? []).Where(h => live.Contains(h.InstanceId))];
    }

    private static bool IsValidEndpoint(string endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && !string.IsNullOrEmpty(uri.Host);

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
