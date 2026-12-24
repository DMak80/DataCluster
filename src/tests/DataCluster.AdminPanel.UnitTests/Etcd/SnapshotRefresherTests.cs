using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class SnapshotRefresherTests
{
    [Fact]
    public async Task Reads_SeededDomain_And_BuildsSnapshot()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":3,"created_unix":1759330000}""",
            ["/etcd/nodes/1/state"] = "RUNNING",
            ["/etcd/nodes/1/placed_on"] = "local",
            ["/etcd/nodes/2/state"] = "RUNNING",
            ["/etcd/nodes/3/state"] = "RUNNING",
            ["/workers/api_tls/etcdnode"] = CertJson(serverPem, serverKey, caPem),
            ["/workers/api_tls/clients/adminpanel"] = CertJson(clientPem, clientKey, null),
            ["/settings/services/adminpanel/api-client"] = "true",
            ["/etcd/snapshots"] = """{"state":"OK","last_uploaded_unix":1759330000,"interval_min":60}""",
        });
        var store = new SnapshotStore();
        var health = new EtcdNodeHealthStore();
        health.Replace([new WorkerHealth("etcd-node-1", "https://etcd-node-1:8080", WorkerHealthStatus.Healthy, DateTimeOffset.UtcNow, null)]);
        var discovery = new DiscoveryStore();
        discovery.Replace([new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)]);
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, health, discovery,
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        PanelKeyPrefixes.All.Should().Equal(
            "/etcd/config", "/etcd/nodes/", "/etcd/snapshots", "/settings/services/",
            "/settings/adminpanel/", "/settings/docker/network", "/workers/api_tls/");
        data.LastPrefixes.Should().Equal(PanelKeyPrefixes.All);
        var snapshot = store.Current!;
        snapshot.EtcdStatus.Reachable.Should().BeTrue();
        snapshot.Domain!.DeclaredNodes.Should().Be(3);
        snapshot.Domain.Nodes.Should().HaveCount(3);
        snapshot.WorkerEndpoints.Should().ContainSingle(e => e.InstanceId == "etcd-node-1");
        snapshot.WorkerCerts.Should().Contain(e => e.Name == "etcdnode");
        snapshot.WorkerCerts.Should().Contain(e => e.Name == "adminpanel");
        snapshot.ServerClientCaPem.Should().Be(caPem);
        snapshot.ApiClientServices.Should().Equal("adminpanel");
        snapshot.SnapshotExport!.State.Should().Be("OK");
        snapshot.WorkerHealth.Should().ContainSingle();
        snapshot.ParseErrors.Should().BeEmpty();
    }

    [Fact]
    public async Task Maintenance_PartiallyReachable_MapsEndpoints()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        data.Maintenance =
        [
            new MaintenanceMember(42, "http://etcd1:2379", true, "3.5.21", 1024, true, 1, []),
            new MaintenanceMember(43, "http://etcd2:2379", false, "", 0, false, 0, ["status unavailable"]),
        ];
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var status = store.Current!.EtcdStatus;
        status.ActiveEndpoint.Should().Be("http://etcd1:2379");
        status.Endpoints.Should().HaveCount(2);
        var first = status.Endpoints[0];
        first.Url.Should().Be("http://etcd1:2379");
        first.Reachable.Should().BeTrue();
        first.Version.Should().Be("3.5.21");
        first.DbSizeBytes.Should().Be(1024);
        first.LeaderMemberId.Should().Be(42);
        first.RaftIndex.Should().BeNull();
        first.RaftTerm.Should().Be(1);
        first.LatencyMs.Should().NotBeNull();
        var second = status.Endpoints[1];
        second.Url.Should().Be("http://etcd2:2379");
        second.Reachable.Should().BeFalse();
        second.LatencyMs.Should().BeNull();
        second.Version.Should().BeNull();
        second.DbSizeBytes.Should().BeNull();
        second.LeaderMemberId.Should().BeNull();
        second.RaftTerm.Should().BeNull();
        second.Errors.Should().Equal("status unavailable");
    }

    [Fact]
    public async Task AllEndpointsDead_KeepsPreviousSnapshot_AndCountsFailures()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":3}""",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);
        var before = store.Current!;

        data.FailMaintenance = true;
        var first = await refresher.RefreshOnceAsync(CancellationToken.None);
        var second = await refresher.RefreshOnceAsync(CancellationToken.None);

        first.IsSuccess.Should().BeFalse();
        second.IsSuccess.Should().BeFalse();
        store.Current!.BuiltAtUtc.Should().Be(before.BuiltAtUtc);
        store.Current.Domain.Should().BeSameAs(before.Domain);
        store.Current.EtcdStatus.Reachable.Should().BeFalse();
        store.Current.EtcdStatus.ConsecutiveFailures.Should().Be(2);
    }

    [Fact]
    public async Task BrokenKey_GoesToParseErrors()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = "{not-json",
            ["/settings/services/bad/api-client"] = "maybe",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current!.ParseErrors.Should().Contain(e => e.Key == "/etcd/config");
        store.Current.ParseErrors.Should().Contain(e => e.Key == "/settings/services/bad/api-client");
    }


    [Fact]
    public async Task HealthStoreChanges_AreAppliedOnUnchangedTick()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var health = new EtcdNodeHealthStore();
        var discovery = new DiscoveryStore();
        discovery.Replace([new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)]);
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([new WorkerUnhealthyRule()]), store, health, discovery,
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);

        health.Replace(
        [
            new WorkerHealth("etcd-node-1", "https://etcd-node-1:8080",
                WorkerHealthStatus.Degraded, DateTimeOffset.UtcNow, "503"),
            new WorkerHealth("gone", "https://gone:8080",
                WorkerHealthStatus.Unreachable, DateTimeOffset.UtcNow, "timeout"),
        ]);
        await refresher.RefreshOnceAsync(CancellationToken.None);

        store.Current!.WorkerHealth.Should().ContainSingle(w => w.Status == WorkerHealthStatus.Degraded);
        store.Current.WorkerHealth.Should().NotContain(w => w.InstanceId == "gone");
        store.Current.Alerts.Should().Contain(a => a.Id == "worker-unhealthy:etcdnode/etcd-node-1");
    }

    [Fact]
    public async Task DiscoveryListChange_IsAppliedOnUnchangedTick()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var health = new EtcdNodeHealthStore();
        var discovery = new DiscoveryStore();
        var n1 = new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1);
        var n2 = new WorkerEndpoint("etcd-node-2", "https://etcd-node-2:8080", 2);
        discovery.Replace([n1]);
        health.Replace(
        [
            new WorkerHealth("etcd-node-1", "https://etcd-node-1:8080",
                WorkerHealthStatus.Healthy, DateTimeOffset.UtcNow, null),
            new WorkerHealth("gone", "https://gone:8080",
                WorkerHealthStatus.Unreachable, DateTimeOffset.UtcNow, "timeout"),
        ]);
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, health, discovery,
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.WorkerEndpoints.Should().Equal(n1);

        discovery.Replace([n2]);
        health.Replace(
        [
            new WorkerHealth("etcd-node-1", "https://etcd-node-1:8080",
                WorkerHealthStatus.Unreachable, DateTimeOffset.UtcNow, "timeout"),
            new WorkerHealth("etcd-node-2", "https://etcd-node-2:8080",
                WorkerHealthStatus.Healthy, DateTimeOffset.UtcNow, null),
        ]);
        var second = await refresher.RefreshOnceAsync(CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        store.Current!.WorkerEndpoints.Should().Equal(n2);
        store.Current.WorkerHealth.Should().Contain(w => w.InstanceId == "etcd-node-2");
        store.Current.WorkerHealth.Should().NotContain(w => w.InstanceId == "etcd-node-1");
    }

    [Fact]
    public async Task KeysReadFailed_FailsTick_KeepsPreviousData()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);
        var before = store.Current!;

        data.FailKeys = true;
        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        store.Current!.Domain.Should().BeSameAs(before.Domain);
        store.Current.WorkerCerts.Should().BeSameAs(before.WorkerCerts);
        store.Current.EtcdStatus.Reachable.Should().BeFalse();
        store.Current.EtcdStatus.ConsecutiveFailures.Should().Be(1);
    }

    [Fact]
    public async Task MembersFailure_KeepsTickSuccess_AddsMetaError()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        data.FailMembers = true;
        data.Alarms = [new PanelAlarm(42, PanelAlarmType.NoSpace)];
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var status = store.Current!.EtcdStatus;
        status.Members.Should().BeEmpty();
        status.Alarms.Should().ContainSingle().Which.Should().Be(new PanelAlarm(42, PanelAlarmType.NoSpace));
        status.ActiveEndpoint.Should().Be("http://etcd1:2379");
        status.Endpoints.Single(e => e.Url == status.ActiveEndpoint).Errors
            .Should().Contain(e => e.StartsWith("cluster/members: ", StringComparison.Ordinal));
        status.QuorumSuspected.Should().BeFalse();
    }

    [Fact]
    public async Task AlarmsFailure_KeepsTickSuccess_AddsMetaError()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        data.FailAlarms = true;
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var status = store.Current!.EtcdStatus;
        status.Alarms.Should().BeEmpty();
        status.Members.Should().ContainSingle().Which.Id.Should().Be(42);
        status.ActiveEndpoint.Should().Be("http://etcd1:2379");
        status.Endpoints.Single(e => e.Url == status.ActiveEndpoint).Errors
            .Should().Contain(e => e.StartsWith("cluster/alarms: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MaintenanceFailure_KeepsPreviousSnapshotAndCountsFailures()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);
        var before = store.Current!;

        data.FailMaintenance = true;
        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        store.Current!.EtcdStatus.Endpoints.Should().BeEmpty();
        store.Current.Domain.Should().BeSameAs(before.Domain);
        store.Current.WorkerCerts.Should().BeSameAs(before.WorkerCerts);
        store.Current.EtcdStatus.ConsecutiveFailures.Should().Be(1);
    }

    [Fact]
    public async Task ClusterMetadata_MapsLeaderAlarmsAndEndpoints()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        data.Members =
        [
            new PanelMember(42, "etcd1", ["http://etcd1:2380"], ["http://etcd1:2379"]),
            new PanelMember(11, "etcd2", ["http://etcd2:2380"], ["http://etcd2:2379"], IsLearner: true),
        ];
        data.Alarms = [new PanelAlarm(42, PanelAlarmType.NoSpace), new PanelAlarm(11, PanelAlarmType.Corrupt)];
        data.Maintenance =
        [
            new MaintenanceMember(42, "http://etcd1:2379", true, "3.5.21", 1024, true, 3, []),
            new MaintenanceMember(11, "http://etcd2:2379", true, "3.5.21", 2048, false, 3, []),
        ];
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var status = store.Current!.EtcdStatus;
        status.Members.Should().HaveCount(2);
        status.Members[0].Id.Should().Be(42);
        status.Members[0].Name.Should().Be("etcd1");
        status.Members[0].PeerUrls.Should().Equal("http://etcd1:2380");
        status.Members[0].ClientUrls.Should().Equal("http://etcd1:2379");
        status.Members[0].IsLearner.Should().BeFalse();
        status.Members[1].Id.Should().Be(11);
        status.Members[1].IsLearner.Should().BeTrue();
        status.Alarms.Should().Equal(
            new PanelAlarm(42, PanelAlarmType.NoSpace),
            new PanelAlarm(11, PanelAlarmType.Corrupt));
        status.Endpoints.Should().HaveCount(2);
        status.Endpoints[0].Url.Should().Be("http://etcd1:2379");
        status.Endpoints[0].LeaderMemberId.Should().Be(42);
        status.Endpoints[1].Url.Should().Be("http://etcd2:2379");
        status.Endpoints[1].LeaderMemberId.Should().BeNull();
        status.Endpoints[1].DbSizeBytes.Should().Be(2048);
        status.ActiveEndpoint.Should().Be("http://etcd1:2379");
    }

    [Fact]
    public async Task AllReachableWithoutLeader_SuspectsQuorum()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        data.Maintenance = [new MaintenanceMember(42, "http://etcd1:2379", true, "3.5.21", 1024, false, 1, [])];
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.EtcdStatus.QuorumSuspected.Should().BeTrue();

        data.Maintenance = [new MaintenanceMember(42, "http://etcd1:2379", true, "3.5.21", 1024, true, 0, [])];
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.EtcdStatus.QuorumSuspected.Should().BeTrue();

        data.Maintenance = [new MaintenanceMember(42, "http://etcd1:2379", true, "3.5.21", 1024, true, 1, [])];
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.EtcdStatus.QuorumSuspected.Should().BeFalse();
    }

    [Fact]
    public async Task RedactedKeyError_GoesToParseErrors()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
            ["/settings/services/adminpanel/api-client"] = "true",
        });
        data.KeyErrors.Add(new KeyParseError(
            "/workers/api_tls/etcdnode",
            "redacted value unavailable: value is not a JSON object; redaction required"));
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var snapshot = store.Current!;
        snapshot.ParseErrors.Should().Contain(e => e.Key == "/workers/api_tls/etcdnode"
            && e.Reason == "redacted value unavailable: value is not a JSON object; redaction required");
        snapshot.Domain!.DeclaredNodes.Should().Be(1);
        snapshot.ApiClientServices.Should().Equal("adminpanel");
    }

    [Fact]
    public async Task FailTick_UsesCurrentDiscoveryList()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var health = new EtcdNodeHealthStore();
        var discovery = new DiscoveryStore();
        var n1 = new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1);
        discovery.Replace([n1]);
        health.Replace([new WorkerHealth("etcd-node-1", "https://etcd-node-1:8080", WorkerHealthStatus.Healthy, DateTimeOffset.UtcNow, null)]);
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([new WorkerApiUnreachableRule()]), store, health, discovery,
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.WorkerEndpoints.Should().Equal(n1);

        discovery.Replace([]);
        data.FailMaintenance = true;
        var second = await refresher.RefreshOnceAsync(CancellationToken.None);

        second.IsSuccess.Should().BeFalse();
        store.Current!.WorkerEndpoints.Should().BeEmpty();
        store.Current.WorkerHealth.Should().BeEmpty();
        store.Current.Alerts.Should().Contain(a => a.Id == "worker-api-unreachable:etcdnode");
    }

    internal static string CertJson(string certPem, string keyPem, string? caPem)
    {
        var payload = new Dictionary<string, object?>
        {
            ["cert_pem"] = certPem,
            ["key_pem"] = keyPem,
            ["updated_unix"] = 1757000000L,
            ["updated_by"] = "etcdnode",
        };
        if (caPem is not null)
            payload["client_ca_pem"] = caPem;
        return System.Text.Json.JsonSerializer.Serialize(payload);
    }
}

/// <summary>In-memory шлюз данных API панели для юнит-тестов тика.</summary>
internal sealed class StubAdminPanelDataGateway(IReadOnlyDictionary<string, string> keys) : IAdminPanelDataGateway
{
    public bool FailKeys { get; set; }
    public bool FailMembers { get; set; }
    public bool FailAlarms { get; set; }
    public bool FailMaintenance { get; set; }
    public IReadOnlyList<PanelMember> Members { get; set; } =
        [new PanelMember(42, "etcd1", ["http://peer"], ["http://client"])];
    public IReadOnlyList<PanelAlarm> Alarms { get; set; } = [];
    public IReadOnlyList<MaintenanceMember> Maintenance { get; set; } =
        [new MaintenanceMember(42, "http://etcd1:2379", true, "3.5.21", 1024, true, 1, [])];
    public IReadOnlyList<string>? LastPrefixes { get; private set; }
    public List<KeyParseError> KeyErrors { get; } = [];

    public Task<Result<KeysReadResult>> ReadKeysAsync(IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        LastPrefixes = prefixes;
        if (FailKeys)
            return Task.FromResult(Result<KeysReadResult>.Failed(new InvalidOperationException("keys unavailable")));
        IReadOnlyList<PanelKey> items = [.. keys
            .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
            .Select(kv => new PanelKey(kv.Key, kv.Value, 1))];
        return Task.FromResult(Result<KeysReadResult>.Success(new KeysReadResult(items, [.. KeyErrors])));
    }

    public Task<Result<IReadOnlyList<PanelMember>>> ReadMembersAsync(CancellationToken ct)
        => Task.FromResult(FailMembers
            ? Result<IReadOnlyList<PanelMember>>.Failed(new InvalidOperationException("members unavailable"))
            : Result<IReadOnlyList<PanelMember>>.Success(Members));

    public Task<Result<IReadOnlyList<PanelAlarm>>> ReadAlarmsAsync(CancellationToken ct)
        => Task.FromResult(FailAlarms
            ? Result<IReadOnlyList<PanelAlarm>>.Failed(new InvalidOperationException("alarms unavailable"))
            : Result<IReadOnlyList<PanelAlarm>>.Success(Alarms));

    public Task<Result<IReadOnlyList<MaintenanceMember>>> ReadMaintenanceAsync(CancellationToken ct)
        => Task.FromResult(FailMaintenance
            ? Result<IReadOnlyList<MaintenanceMember>>.Failed(new InvalidOperationException("maintenance unavailable"))
            : Result<IReadOnlyList<MaintenanceMember>>.Success(Maintenance));
}

/// <summary>In-memory etcd gateway для юнит-тестов тика/настроек.</summary>
internal sealed class StubEtcdGateway(IReadOnlyDictionary<string, string> keys) : IEtcdGateway
{
    public bool FailAll { get; set; }
    public string? FailEndpoint { get; set; }
    public List<string> GetCalls { get; } = [];

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
    {
        if (FailAll || endpoint == FailEndpoint)
            return Task.FromResult(Result<IReadOnlyList<Kv>>.Failed(new HttpRequestException("down")));
        IReadOnlyList<Kv> result = [.. keys
            .Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(kv => new Kv(kv.Key, kv.Value, 1))];
        return Task.FromResult(Result<IReadOnlyList<Kv>>.Success(result));
    }

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
    {
        GetCalls.Add(key);
        if (FailAll || endpoint == FailEndpoint)
            return Task.FromResult(Result<Kv?>.Failed(new HttpRequestException("down")));
        return Task.FromResult(Result<Kv?>.Success(keys.TryGetValue(key, out var value)
            ? new Kv(key, value, 1)
            : null));
    }

    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(FailAll || endpoint == FailEndpoint
            ? Result<EtcdStatusPayload>.Failed(new HttpRequestException("down"))
            : Result<EtcdStatusPayload>.Success(new EtcdStatusPayload("3.5.21", 1, 42, 1, 1, 1)));

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success(
            [new EtcdMember(42, "etcd1", ["http://peer"], ["http://client"])]));

    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<EtcdAlarm>>.Success([]));

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => throw new NotSupportedException();
}
