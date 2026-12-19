using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.Shared.Etcd.Client;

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
            ["adminpanel"], "ca-pem", [], [], [new KeyParseError("/x", "bad")]);

        snapshot.BuiltAtUtc.Should().Be(at);
        snapshot.EtcdStatus.Should().Be(etcd);
        snapshot.WorkerCerts.Should().ContainSingle();
        snapshot.ApiClientServices.Should().Equal("adminpanel");
        snapshot.ServerClientCaPem.Should().Be("ca-pem");
        snapshot.ParseErrors.Should().ContainSingle();
    }
}
