using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;
using DataCluster.AdminPanel.Etcd;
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
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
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
            gateway, new AlertEngine([]), store, health, discovery,
            Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var snapshot = store.Current!;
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
    public async Task EndpointDown_FailsOver_OnSecondEndpoint()
    {
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        }) { FailEndpoint = "http://dead:2379" };
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            gateway, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { Endpoints = ["http://dead:2379", "http://etcd:2379"] }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current!.EtcdStatus.ActiveEndpoint.Should().Be("http://etcd:2379");
        store.Current.EtcdStatus.Endpoints.Should().HaveCount(2);
    }

    [Fact]
    public async Task AllEndpointsDead_KeepsPreviousSnapshot_AndCountsFailures()
    {
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":3}""",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            gateway, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);
        var before = store.Current!;

        gateway.FailAll = true;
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
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = "{not-json",
            ["/settings/services/bad/api-client"] = "maybe",
        });
        var store = new SnapshotStore();
        var refresher = new SnapshotRefresher(
            gateway, new AlertEngine([]), store, new EtcdNodeHealthStore(), new DiscoveryStore(),
            Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            new FixedTimeProvider(), NullLogger<SnapshotRefresher>.Instance);

        await refresher.RefreshOnceAsync(CancellationToken.None);

        store.Current!.ParseErrors.Should().Contain(e => e.Key == "/etcd/config");
        store.Current.ParseErrors.Should().Contain(e => e.Key == "/settings/services/bad/api-client");
    }


    [Fact]
    public async Task HealthStoreChanges_AreAppliedOnUnchangedTick()
    {
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/etcd/config"] = """{"nodes":1}""",
        });
        var store = new SnapshotStore();
        var health = new EtcdNodeHealthStore();
        var discovery = new DiscoveryStore();
        discovery.Replace([new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1)]);
        var refresher = new SnapshotRefresher(
            gateway, new AlertEngine([new WorkerUnhealthyRule()]), store, health, discovery,
            Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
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
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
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
            gateway, new AlertEngine([]), store, health, discovery,
            Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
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
