using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests.S3;

/// <summary>Тесты 13 правил алертов s3-* и правила канала 2 (arch/adminpanel/processes/q-s3-alerts.md).</summary>
public class S3AlertRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static long NowUnix => Now.ToUnixTimeSeconds();

    private static S3ClusterInfo Cluster(
        string name = "backups",
        string state = "ACTIVE",
        long createdUnix = 0,
        string? endpoints = "s3w-backups-east1:9000",
        IReadOnlyList<S3NodeInfo>? nodes = null,
        IReadOnlyList<S3ReplicationLink>? links = null,
        IReadOnlyList<string>? denylist = null,
        S3ConnectivityInfo? connectivity = null,
        S3SyncInfo? sync = null)
        => new(
            name, state, "owns3", 1, false, "s3w-backups-root", [], createdUnix, endpoints,
            nodes ?? [], links ?? [], denylist ?? [], connectivity, sync, 0);

    private static S3NodeInfo Node(
        string name = "east1",
        string state = "RUNNING",
        string? placedOn = null,
        S3Placement? placement = null,
        S3Resources? resources = null,
        S3Usage? usage = null,
        bool denied = false)
        => new(name, state, placedOn, placement, resources, usage, denied);

    private static EtcdSnapshot Snapshot(
        S3ClusterInfo[]? clusters = null,
        KeyParseError[]? errors = null,
        bool addressesKnown = false,
        ActiveWorkerAddress[]? addresses = null)
        => TestSnapshots.Healthy(Now) with
        {
            S3Clusters = clusters ?? [],
            ParseErrors = errors ?? [],
            S3WorkerAddressesKnown = addressesKnown,
            S3WorkerActiveAddresses = addresses ?? [],
        };

    private static AlertContext Context => new(null, Now, 3);

    private static void AssertCanonical(Alert alert, string kind, string target, AlertSeverity severity)
    {
        alert.Id.Should().Be($"{kind}:{target}");
        alert.Kind.Should().Be(kind);
        alert.Severity.Should().Be(severity);
        alert.Target.Should().Be(target);
        alert.Message.Should().NotBeNullOrWhiteSpace();
        alert.Hint.Should().NotBeNullOrWhiteSpace();
        alert.RemedyText.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void NotInitialized_Info()
    {
        var snapshot = Snapshot([Cluster(state: "NOT_INITIALIZED")]);

        var alert = new S3ClusterNotInitializedRule().Evaluate(snapshot, Context).Single();

        AssertCanonical(alert, "s3-cluster-not-initialized", "backups", AlertSeverity.Info);
    }

    [Fact]
    public void ToRemove_Info()
    {
        var snapshot = Snapshot([Cluster(state: "TO_REMOVE")]);

        var alert = new S3ClusterToRemoveRule().Evaluate(snapshot, Context).Single();

        AssertCanonical(alert, "s3-cluster-to-remove", "backups", AlertSeverity.Info);
    }

    [Fact]
    public void NonRunningNode_Critical()
    {
        var snapshot = Snapshot([Cluster(
            createdUnix: NowUnix - 600,
            nodes: [Node(state: "UNREACHABLE")])]);

        var alert = new S3NodeNotRunningRule().Evaluate(snapshot, Context).Single();

        AssertCanonical(alert, "s3-node-not-running", "backups", AlertSeverity.Critical);
    }

    [Fact]
    public void FreshProvisioning_IsNotAlerted()
    {
        var rule = new S3NodeNotRunningRule();
        var fresh = Snapshot([Cluster(
            createdUnix: NowUnix - 30,
            nodes: [Node(state: "PROVISIONING")])]);
        var stale = Snapshot([Cluster(
            createdUnix: NowUnix - 61,
            nodes: [Node(state: "PROVISIONING")])]);

        rule.Evaluate(fresh, Context).Should().BeEmpty();
        AssertCanonical(
            rule.Evaluate(stale, Context).Single(),
            "s3-node-not-running", "backups", AlertSeverity.Critical);
    }

    [Fact]
    public void EndpointsMissing_Critical()
    {
        var rule = new S3EndpointsMissingRule();
        var missing = Snapshot([Cluster(endpoints: null, nodes: [Node()])]);
        var empty = Snapshot([Cluster(endpoints: "  ", nodes: [Node()])]);
        var present = Snapshot([Cluster(endpoints: "s3w-backups-east1:9000", nodes: [Node()])]);

        AssertCanonical(rule.Evaluate(missing, Context).Single(), "s3-endpoints-missing", "backups", AlertSeverity.Critical);
        AssertCanonical(rule.Evaluate(empty, Context).Single(), "s3-endpoints-missing", "backups", AlertSeverity.Critical);
        rule.Evaluate(present, Context).Should().BeEmpty();
    }

    [Fact]
    public void ConnectivityDown_AndDegraded()
    {
        var emptyLinks = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        var down = Snapshot([Cluster(connectivity: new S3ConnectivityInfo("DOWN", NowUnix, emptyLinks, null))]);
        var degraded = Snapshot([Cluster(connectivity: new S3ConnectivityInfo("DEGRADED", NowUnix, emptyLinks, null))]);
        var ok = Snapshot([Cluster(connectivity: new S3ConnectivityInfo("OK", NowUnix, emptyLinks, null))]);

        AssertCanonical(
            new S3ConnectivityDownRule().Evaluate(down, Context).Single(),
            "s3-connectivity-down", "backups", AlertSeverity.Critical);
        new S3ConnectivityDownRule().Evaluate(degraded, Context).Should().BeEmpty();

        AssertCanonical(
            new S3ConnectivityDegradedRule().Evaluate(degraded, Context).Single(),
            "s3-connectivity-degraded", "backups", AlertSeverity.Warning);
        new S3ConnectivityDegradedRule().Evaluate(ok, Context).Should().BeEmpty();
    }

    [Fact]
    public void SyncDiverged_AndLagging()
    {
        var diverged = Snapshot([Cluster(sync: new S3SyncInfo("DIVERGED", NowUnix, [], null))]);
        var lagging = Snapshot([Cluster(sync: new S3SyncInfo("LAGGING", NowUnix, [], null))]);
        var synced = Snapshot([Cluster(sync: new S3SyncInfo("SYNCED", NowUnix, [], null))]);

        AssertCanonical(
            new S3SyncDivergedRule().Evaluate(diverged, Context).Single(),
            "s3-sync-diverged", "backups", AlertSeverity.Critical);
        new S3SyncDivergedRule().Evaluate(lagging, Context).Should().BeEmpty();

        AssertCanonical(
            new S3SyncLaggingRule().Evaluate(lagging, Context).Single(),
            "s3-sync-lagging", "backups", AlertSeverity.Warning);
        new S3SyncLaggingRule().Evaluate(synced, Context).Should().BeEmpty();
    }

    [Fact]
    public void SyncStale_AndDiskUsageHigh()
    {
        var stale = Snapshot([Cluster(
            nodes: [Node()],
            sync: new S3SyncInfo("SYNCED", NowUnix - 301, [], null))]);
        var missing = Snapshot([Cluster(nodes: [Node()])]);
        var fresh = Snapshot([Cluster(
            nodes: [Node()],
            sync: new S3SyncInfo("SYNCED", NowUnix - 100, [], null))]);
        var disk = Snapshot([Cluster(nodes: [Node(
            usage: new S3Usage(900, 1000, NowUnix))])]);
        var normalDisk = Snapshot([Cluster(nodes: [Node(
            usage: new S3Usage(500, 1000, NowUnix))])]);

        AssertCanonical(
            new S3SyncStaleRule().Evaluate(stale, Context).Single(),
            "s3-sync-stale", "backups", AlertSeverity.Warning);
        AssertCanonical(
            new S3SyncStaleRule().Evaluate(missing, Context).Single(),
            "s3-sync-stale", "backups", AlertSeverity.Warning);
        new S3SyncStaleRule().Evaluate(fresh, Context).Should().BeEmpty();

        AssertCanonical(
            new S3NodeDiskUsageHighRule().Evaluate(disk, Context).Single(),
            "s3-node-disk-usage-high", "backups", AlertSeverity.Warning);
        new S3NodeDiskUsageHighRule().Evaluate(normalDisk, Context).Should().BeEmpty();
    }

    [Fact]
    public void DiskUsageHigh_ByDeclaredDiskQuota()
    {
        const long gib = 1024L * 1024 * 1024;
        var snapshot = Snapshot([Cluster(nodes: [Node(
            resources: new S3Resources("2", "4Gi", "1Gi"),
            usage: new S3Usage(2 * gib, 10 * gib, NowUnix))])]);

        var alert = new S3NodeDiskUsageHighRule().Evaluate(snapshot, Context).Single();

        AssertCanonical(alert, "s3-node-disk-usage-high", "backups", AlertSeverity.Warning);
    }

    [Fact]
    public void SameHost_AndNodeNotInMesh_AndKeyMalformed()
    {
        var sameHost = Snapshot([Cluster(nodes: [
            Node("east1", placedOn: "h1"),
            Node("east2", placedOn: "h1"),
        ])]);
        AssertCanonical(
            new S3NodesSameHostRule().Evaluate(sameHost, Context).Single(),
            "s3-nodes-same-host", "backups", AlertSeverity.Warning);

        var notInMesh = Snapshot([Cluster(
            nodes: [Node("east1"), Node("east2")],
            links: [new S3ReplicationLink("east1", "east1")])]);
        AssertCanonical(
            new S3NodeNotInMeshRule().Evaluate(notInMesh, Context).Single(),
            "s3-node-not-in-mesh", "backups", AlertSeverity.Warning);

        var malformed = Snapshot(errors: [new KeyParseError("/s3/clusters/backups/config", "invalid JSON")]);
        AssertCanonical(
            new S3KeyMalformedRule().Evaluate(malformed, Context).Single(),
            "s3-key-malformed", "backups", AlertSeverity.Warning);
    }

    [Fact]
    public void S3WorkerApiUnreachable_Critical()
    {
        var rule = new S3WorkerApiUnreachableRule();
        var knownEmpty = Snapshot(addressesKnown: true, addresses: []);
        var knownNonEmpty = Snapshot(
            addressesKnown: true,
            addresses: [new ActiveWorkerAddress("s3worker-a", "https://s3worker-a:8080")]);
        var unknown = Snapshot(addressesKnown: false, addresses: []);

        AssertCanonical(
            rule.Evaluate(knownEmpty, Context).Single(),
            "worker-api-unreachable", "s3worker", AlertSeverity.Critical);
        rule.Evaluate(knownNonEmpty, Context).Should().BeEmpty();
        rule.Evaluate(unknown, Context).Should().BeEmpty();
    }
}
