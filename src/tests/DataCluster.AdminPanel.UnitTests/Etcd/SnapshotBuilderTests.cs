using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;

namespace DataCluster.AdminPanel.UnitTests;

public class SnapshotBuilderTests
{
    [Fact]
    public void Build_AssemblesAllParts()
    {
        var at = new DateTimeOffset(2026, 8, 22, 12, 0, 0, TimeSpan.Zero);
        var etcd = TestSnapshots.HealthyEtcd(at);
        var cert = new WorkerApiCert("thumb", "CN=x", "CN=ca", ["x"], at, at.AddDays(1), 1, "etcdnode");

        var snapshot = SnapshotBuilder.Build(
            at, etcd, new EtcdDomainInfo(2, 1, []), new EtcdSnapshotExportInfo("OK", 1, null, null, null, 60, null),
            [new WorkerCertEntry("etcdnode", cert)],
            ["adminpanel"], "ca-pem", [], [], [], [], false, [new KeyParseError("/x", "bad")]);

        snapshot.BuiltAtUtc.Should().Be(at);
        snapshot.EtcdStatus.Should().Be(etcd);
        snapshot.WorkerCerts.Should().ContainSingle();
        snapshot.ApiClientServices.Should().Equal("adminpanel");
        snapshot.ServerClientCaPem.Should().Be("ca-pem");
        snapshot.ParseErrors.Should().ContainSingle();
    }

    [Fact]
    public void Build_PassesS3Clusters()
    {
        var at = new DateTimeOffset(2026, 8, 22, 12, 0, 0, TimeSpan.Zero);
        var etcd = TestSnapshots.HealthyEtcd(at);
        var cluster = new S3ClusterInfo(
            "backups", "ACTIVE", "owns3", 2, true, "s3w-backups-root",
            [], 100, null, [], [], [], null, null, 0);
        var addresses = new[] { new ActiveWorkerAddress("s3worker-a", "https://s3worker-a:8080") };
        var errors = new[] { new KeyParseError("/s3/clusters/backups/config", "invalid JSON in config") };

        var snapshot = SnapshotBuilder.Build(
            at, etcd, null, null, [], [], null, [], [],
            [cluster], addresses, true, errors);

        snapshot.S3Clusters.Should().Equal(cluster);
        snapshot.S3WorkerActiveAddresses.Should().Equal(addresses);
        snapshot.S3WorkerAddressesKnown.Should().BeTrue();
        snapshot.ParseErrors.Should().Equal(errors);
    }
}
