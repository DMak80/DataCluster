using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging;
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
            ["/etcd/nodes/7f3c9a21b4e60d58/state"] = "RUNNING",
            ["/etcd/nodes/7f3c9a21b4e60d58/placed_on"] = "local",
            ["/etcd/nodes/8f3c9a21b4e60d58/state"] = "RUNNING",
            ["/etcd/nodes/9f3c9a21b4e60d58/state"] = "RUNNING",
            ["/workers/api_tls/etcdnode"] = CertJson(serverPem, serverKey, caPem),
            ["/workers/api_tls/clients/adminpanel"] = CertJson(clientPem, clientKey, null),
            ["/settings/services/adminpanel/api-client"] = "true",
            ["/etcd/snapshots"] = """{"state":"OK","last_uploaded_unix":1759330000,"interval_min":60}""",
        });
        var store = new SnapshotStore();
        var health = new EtcdNodeHealthStore();
        health.Replace([new WorkerHealth("etcd-node-00a3-7f3c9a21b4e60d58", "https://etcd-node-00a3-7f3c9a21b4e60d58:8080", WorkerHealthStatus.Healthy, DateTimeOffset.UtcNow, null)]);
        var discovery = new DiscoveryStore();
        discovery.Replace([new WorkerEndpoint("etcd-node-00a3-7f3c9a21b4e60d58", "https://etcd-node-00a3-7f3c9a21b4e60d58:8080", 1)]);
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, health, discovery,
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        PanelKeyPrefixes.All.Should().Equal(
            "/etcd/config", "/etcd/nodes/", "/etcd/snapshots", "/settings/services/",
            "/settings/adminpanel/", "/settings/docker/network", "/workers/api_tls/", "/s3/clusters/");
        data.LastPrefixes.Should().Equal(PanelKeyPrefixes.All);
        var snapshot = store.Current!;
        snapshot.EtcdStatus.Reachable.Should().BeTrue();
        snapshot.Domain!.DeclaredNodes.Should().Be(3);
        snapshot.Domain.Nodes.Should().HaveCount(3);
        snapshot.WorkerEndpoints.Should().ContainSingle(e => e.InstanceId == "etcd-node-00a3-7f3c9a21b4e60d58");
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
    public async Task FailTick_KeepsPreviousS3Projection_AndS3WorkerAddresses()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
            ["/s3/clusters/backups/config"] = """{"platform":"owns3","nodes":2,"created_unix":100}""",
            ["/s3/clusters/backups/secrets"] = """{"root_user":"s3w-backups-root"}""",
        });
        var store = new SnapshotStore();
        var channel1 = new StubChannel1WorkerClient(
        [
            new WorkerAddressStatusItem("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active, false, 100),
            new WorkerAddressStatusItem("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Stale, false, 100),
        ]);
        var refresher = new SnapshotRefresher(
            data,
            new AlertEngine([new S3WorkerApiUnreachableRule()]),
            store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance,
            channel1, new WorkerAddressSelector());

        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var before = store.Current!;
        before.S3Clusters.Should().ContainSingle(c => c.Name == "backups" && c.RootUser == "s3w-backups-root");
        before.S3WorkerActiveAddresses.Should().Equal(
            new ActiveWorkerAddress("s3worker-a", "https://s3worker-a:8080"));
        before.S3WorkerAddressesKnown.Should().BeTrue();

        data.FailKeys = true;
        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        var after = store.Current!;
        after.EtcdStatus.Reachable.Should().BeFalse();
        after.S3Clusters.Should().BeSameAs(before.S3Clusters);
        after.S3WorkerActiveAddresses.Should().Equal(before.S3WorkerActiveAddresses);
        after.S3WorkerAddressesKnown.Should().BeTrue();
        after.Alerts.Should().NotContain(a => a.Id == "worker-api-unreachable:s3worker");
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

    [Fact]
    public async Task RedactionErrorAppearsOrDisappears_RebuildsSnapshot()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
            ["/settings/services/adminpanel/api-client"] = "true",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var first = store.Current!;
        first.ParseErrors.Should().BeEmpty();

        data.KeyErrors.Add(new KeyParseError(
            "/workers/api_tls/etcdnode",
            "redacted value unavailable: value is not a JSON object; redaction required"));
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var second = store.Current!;
        second.ParseErrors.Should().ContainSingle(e => e.Key == "/workers/api_tls/etcdnode"
            && e.Reason == "redacted value unavailable: value is not a JSON object; redaction required");
        second.Domain!.DeclaredNodes.Should().Be(1);
        second.Domain.Should().NotBeSameAs(first.Domain);

        data.KeyErrors.Clear();
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var third = store.Current!;
        third.ParseErrors.Should().BeEmpty();
        third.Domain!.DeclaredNodes.Should().Be(1);
        third.Domain.Should().NotBeSameAs(second.Domain);

        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.Domain.Should().BeSameAs(third.Domain);
        store.Current.ParseErrors.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshOnceAsync_IncludesPerNodeEtcdnodeCerts()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        const string nodeName = "etcd-node-00a3-7f3c9a21b4e60d58";
        var (nodePem, nodeKey) = TestPki.Issue(caPem, caKeyPem, nodeName, TestPki.ServerAuth);
        using var nodeCert = X509Certificate2.CreateFromPem(nodePem);
        var nodeThumbprint = Convert.ToHexString(SHA256.HashData(nodeCert.RawData)).ToLowerInvariant();
        var nodeCertJson = $$"""{"cert_pem":{{System.Text.Json.JsonSerializer.Serialize(nodePem)}},"key_pem":{{System.Text.Json.JsonSerializer.Serialize(nodeKey)}},"updated_unix":1757123456,"updated_by":"etcdnode"}""";
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1,"created_unix":1759330000}""",
            ["/workers/api_tls/etcdnode"] = CertJson(serverPem, serverKey, caPem),
            ["/workers/api_tls/servers/etcdnode/" + nodeName] = nodeCertJson,
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var snapshot = store.Current!;
        // Индивидуальный серт узла и общий серт сосуществуют под разными именами записей.
        snapshot.WorkerCerts.Should().ContainSingle(e => e.Name == nodeName
            && e.Cert.Thumbprint == nodeThumbprint
            && e.Cert.UpdatedUnix == 1757123456L
            && e.Cert.UpdatedBy == "etcdnode");
        snapshot.WorkerCerts.Should().ContainSingle(e => e.Name == "etcdnode");
        snapshot.ParseErrors.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshOnceAsync_BrokenNodeCert_ReportsParseError()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        const string nodeName = "etcd-node-00a3-7f3c9a21b4e60d58";
        const string nodeKey = "/workers/api_tls/servers/etcdnode/" + nodeName;
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1,"created_unix":1759330000}""",
            ["/workers/api_tls/etcdnode"] = CertJson(serverPem, serverKey, caPem),
            [nodeKey] = """{"cert_pem":"-----BEGIN CERTIFICATE-----\nZZ\n-----END CERTIFICATE-----","key_pem":"broken","updated_unix":1757123456,"updated_by":"etcdnode"}""",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var snapshot = store.Current!;
        snapshot.ParseErrors.Should().Contain(e => e.Key == nodeKey
            && e.Reason.StartsWith("broken certificate PEM:", StringComparison.Ordinal));
        snapshot.WorkerCerts.Should().NotContain(e => e.Name == nodeName);
        snapshot.WorkerCerts.Should().ContainSingle(e => e.Name == "etcdnode");
    }

    [Fact]
    public async Task RefreshOnceAsync_NodeCertKeyChanges_RebuildSnapshot()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        const string nodeName = "etcd-node-00a3-7f3c9a21b4e60d58";
        const string nodeKey = "/workers/api_tls/servers/etcdnode/" + nodeName;
        var (firstPem, firstKey) = TestPki.Issue(caPem, caKeyPem, nodeName, TestPki.ServerAuth);
        var (secondPem, secondKey) = TestPki.Issue(caPem, caKeyPem, nodeName, TestPki.ServerAuth);
        using var firstCert = X509Certificate2.CreateFromPem(firstPem);
        using var secondCert = X509Certificate2.CreateFromPem(secondPem);
        var firstThumbprint = Convert.ToHexString(SHA256.HashData(firstCert.RawData)).ToLowerInvariant();
        var secondThumbprint = Convert.ToHexString(SHA256.HashData(secondCert.RawData)).ToLowerInvariant();
        var keys = new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1,"created_unix":1759330000}""",
            ["/workers/api_tls/etcdnode"] = CertJson(serverPem, serverKey, caPem),
        };
        var data = new StubAdminPanelDataGateway(keys);
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var initial = store.Current!;
        initial.WorkerCerts.Should().ContainSingle(e => e.Name == "etcdnode");
        initial.WorkerCerts.Should().NotContain(e => e.Name == nodeName);

        // Без изменений KV TickUnchanged не пересобирает серты.
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.WorkerCerts.Should().BeSameAs(initial.WorkerCerts);

        // Появление ключа managed-узла инвалидирует TickUnchanged.
        keys[nodeKey] = NodeCertJson(firstPem, firstKey, 1757123456);
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var added = store.Current!;
        added.WorkerCerts.Should().NotBeSameAs(initial.WorkerCerts);
        added.WorkerCerts.Should().ContainSingle(e => e.Name == nodeName
            && e.Cert.Thumbprint == firstThumbprint
            && e.Cert.UpdatedUnix == 1757123456L
            && e.Cert.UpdatedBy == "etcdnode");
        added.WorkerCerts.Should().ContainSingle(e => e.Name == "etcdnode");

        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.WorkerCerts.Should().BeSameAs(added.WorkerCerts);

        // Перевыпуск серта (новый отпечаток и updated_unix) инвалидирует TickUnchanged.
        keys[nodeKey] = NodeCertJson(secondPem, secondKey, 1757999999);
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var reissued = store.Current!;
        reissued.WorkerCerts.Should().NotBeSameAs(added.WorkerCerts);
        reissued.WorkerCerts.Should().ContainSingle(e => e.Name == nodeName
            && e.Cert.Thumbprint == secondThumbprint
            && e.Cert.UpdatedUnix == 1757999999L
            && e.Cert.UpdatedBy == "etcdnode");

        // Удаление ключа инвалидирует TickUnchanged и убирает запись из снапшота.
        keys.Remove(nodeKey);
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var removed = store.Current!;
        removed.WorkerCerts.Should().NotBeSameAs(reissued.WorkerCerts);
        removed.WorkerCerts.Should().NotContain(e => e.Name == nodeName);
        removed.WorkerCerts.Should().ContainSingle(e => e.Name == "etcdnode");
        removed.ParseErrors.Should().BeEmpty();

        static string NodeCertJson(string certPem, string keyPem, long updatedUnix)
            => $$"""{"cert_pem":{{System.Text.Json.JsonSerializer.Serialize(certPem)}},"key_pem":{{System.Text.Json.JsonSerializer.Serialize(keyPem)}},"updated_unix":{{updatedUnix}},"updated_by":"etcdnode"}""";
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

    [Fact]
    public async Task RefreshOnce_ReadsS3Prefix_AndPopulatesClusters()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
            ["/s3/clusters/backups/config"] = """{"platform":"owns3","nodes":2,"created_unix":100}""",
            ["/s3/clusters/backups/secrets"] =
                """{"root_user":"s3w-backups-root","root_password":"do-not-expose","access_key":"it-access-key","secret_key":"it-secret-key"}""",
        });
        var store = new SnapshotStore();
        var channel1 = new StubChannel1WorkerClient(
        [
            new WorkerAddressStatusItem("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active, false, 100),
            new WorkerAddressStatusItem("s3worker-b", "https://s3worker-b:8080", WorkerAddressStatus.Stale, false, 100),
        ]);
        var refresher = new SnapshotRefresher(
            data, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance,
            channel1, new WorkerAddressSelector());

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        PanelKeyPrefixes.All.Should().Contain("/s3/clusters/");
        data.LastPrefixes.Should().Contain("/s3/clusters/");
        var snapshot = store.Current!;
        var cluster = snapshot.S3Clusters.Should().ContainSingle(c => c.Name == "backups").Subject;
        cluster.RootUser.Should().Be("s3w-backups-root");
        cluster.Platform.Should().Be("owns3");
        cluster.NodesDeclared.Should().Be(2);
        cluster.CreatedUnix.Should().Be(100);
        var serialized = JsonSerializer.Serialize(snapshot);
        serialized.Should().NotContain("do-not-expose")
            .And.NotContain("it-access-key")
            .And.NotContain("it-secret-key");
        snapshot.S3WorkerActiveAddresses.Should().Equal(
            new ActiveWorkerAddress("s3worker-a", "https://s3worker-a:8080"));
        snapshot.S3WorkerAddressesKnown.Should().BeTrue();
    }

    [Fact]
    public async Task RefreshOnce_UpdatesS3WorkerAlertOnTickUnchanged()
    {
        var data = new StubAdminPanelDataGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
            ["/s3/clusters/backups/config"] = """{"platform":"owns3","created_unix":100}""",
        });
        var store = new SnapshotStore();
        var channel1 = new StubChannel1WorkerClient();
        using var logger = new CapturingRefresherLogger();
        var refresher = new SnapshotRefresher(
            data,
            new AlertEngine([new S3WorkerApiUnreachableRule()]),
            store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            new FixedTimeProvider(), logger, channel1, new WorkerAddressSelector());
        var active = new[]
        {
            new WorkerAddressStatusItem("s3worker-a", "https://s3worker-a:8080", WorkerAddressStatus.Active, false, 100),
        };
        var activeAddress = new ActiveWorkerAddress("s3worker-a", "https://s3worker-a:8080");

        // Тик 0: отказ канала 1 при previous == null не поднимает алерт и не логирует тело.
        channel1.Failure = new Channel1AgentException(503, "secret-body");
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        store.Current!.S3WorkerAddressesKnown.Should().BeFalse();
        store.Current.S3WorkerActiveAddresses.Should().BeEmpty();
        store.Current.Alerts.Should().NotContain(a => a.Id == "worker-api-unreachable:s3worker");

        // Тик 1: успешный ответ канала 1 с ACTIVE-адресом.
        channel1.Failure = null;
        channel1.Items = active;
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var tick1 = store.Current!;
        tick1.S3WorkerAddressesKnown.Should().BeTrue();
        tick1.S3WorkerActiveAddresses.Should().Equal(activeAddress);
        tick1.Alerts.Should().NotContain(a => a.Id == "worker-api-unreachable:s3worker");

        // Тик 2: KV не менялись (TickUnchanged), канал 1 успешно отдал пустой список.
        channel1.Items = [];
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var tick2 = store.Current!;
        tick2.Domain.Should().BeSameAs(tick1.Domain);
        tick2.S3WorkerAddressesKnown.Should().BeTrue();
        tick2.S3WorkerActiveAddresses.Should().BeEmpty();
        tick2.Alerts.Should().ContainSingle(a =>
            a.Id == "worker-api-unreachable:s3worker" && a.Severity == AlertSeverity.Critical);

        // Тик 3: ACTIVE-адрес вернулся, алерт снимается.
        channel1.Items = active;
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var tick3 = store.Current!;
        tick3.S3WorkerActiveAddresses.Should().Equal(activeAddress);
        tick3.Alerts.Should().NotContain(a => a.Id == "worker-api-unreachable:s3worker");

        // Тик 4: отказ канала 1 сохраняет адреса, флаг и состояние алерта от тика 3.
        channel1.Failure = new Channel1AgentException(503, "secret-body");
        (await refresher.RefreshOnceAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        var tick4 = store.Current!;
        tick4.S3WorkerAddressesKnown.Should().BeTrue();
        tick4.S3WorkerActiveAddresses.Should().Equal(tick3.S3WorkerActiveAddresses);
        tick4.Alerts.Should().NotContain(a => a.Id == "worker-api-unreachable:s3worker");
        logger.Messages.Should().NotContain(m => m.Contains("secret-body", StringComparison.Ordinal));
    }
}

/// <summary>Фейк канала 1 для проверки адресов s3worker в тике снапшота.</summary>
internal sealed class StubChannel1WorkerClient(
    IReadOnlyList<WorkerAddressStatusItem>? items = null) : IChannel1WorkerClient
{
    public IReadOnlyList<WorkerAddressStatusItem> Items { get; set; } = items ?? [];
    public Exception? Failure { get; set; }
    public int Calls { get; private set; }

    public Task<IReadOnlyList<WorkerAddressStatusItem>> GetWorkersAsync(string type, CancellationToken ct)
    {
        Calls++;
        type.Should().Be("s3worker");
        return Failure is not null
            ? Task.FromException<IReadOnlyList<WorkerAddressStatusItem>>(Failure)
            : Task.FromResult(Items);
    }

    public Task<WorkerCountInfo> PutCountAsync(string type, long count, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<WorkerServerCertBatch> PostServerCertAsync(string type, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<WorkerServerCertBatch> GetServerCertAsync(string type, CancellationToken ct)
        => throw new NotSupportedException();
}

/// <summary>Регистратор сообщений лога тика: проверяет, что тело отказа канала 1 не утекает.</summary>
internal sealed class CapturingRefresherLogger : ILogger<SnapshotRefresher>, IDisposable
{
    private readonly List<string> _messages = [];
    public IReadOnlyList<string> Messages
    {
        get { lock (_messages) return [.. _messages]; }
    }

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => new Scope();
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        lock (_messages)
            _messages.Add(formatter(state, exception) + (exception is null ? "" : " " + exception.Message));
    }

    public void Dispose() { }
    private sealed class Scope : IDisposable { public void Dispose() { } }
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
