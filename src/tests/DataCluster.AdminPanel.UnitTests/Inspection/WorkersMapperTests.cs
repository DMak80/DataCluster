using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkersMapperTests
{
    private static WorkerApiCert Cert(string thumbprint)
        => new(thumbprint, "CN=etcdnode", "CN=ca", ["etcdnode"],
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), 1, "etcdnode");

    [Fact]
    public void OnlyEtcdNode_AndPerInstanceApplyStatus()
    {
        var snapshot = TestSnapshots.Healthy(DateTimeOffset.UtcNow) with
        {
            Domain = new EtcdDomainInfo(3, 1, [],
                UsedNames: (IReadOnlySet<string>)new HashSet<string>(
                    ["etcd-node-00a3-1", "etcd-node-00a3-2", "etcd-node-00a3-3"],
                    StringComparer.Ordinal)),
            WorkerCerts =
            [
                new WorkerCertEntry("etcdnode", Cert("common")),
                new WorkerCertEntry("etcd-node-00a3-1", Cert("n1-cert")),
                new WorkerCertEntry("etcd-node-00a3-2", Cert("n2-cert")),
            ],
            WorkerEndpoints =
            [
                new WorkerEndpoint("etcd-node-00a3-1", "https://n1:8080", 1, "n1-cert"),
                new WorkerEndpoint("etcd-node-00a3-2", "https://n2:8080", 2, "old"),
                new WorkerEndpoint("etcd-node-00a3-3", "https://n3:8080", 3, "common"),
                new WorkerEndpoint("etcd-seed", "https://seed:8080", 4, "common"),
                new WorkerEndpoint("etcd1", "https://etcd1:8080", 5, "old"),
                new WorkerEndpoint("etcd2", "https://etcd2:8080", 6),
            ],
            ApiClientServices = ["adminpanel"],
        };

        var dto = WorkersMapper.Map(snapshot, [new CertCheck("etcdnode", true, null, true, false)]);

        dto.Workers.Should().ContainSingle().Which.Worker.Should().Be("etcdnode");
        var worker = dto.Workers[0];
        worker.Instances.Should().Contain(i =>
            i.Instance == "etcd-node-00a3-1" && i.ApplyStatus == "applied" && i.TargetCertThumbprint == "n1-cert");
        worker.Instances.Should().Contain(i =>
            i.Instance == "etcd-node-00a3-2" && i.ApplyStatus == "cert-error" && i.TargetCertThumbprint == "n2-cert");
        worker.Instances.Should().Contain(i =>
            i.Instance == "etcd-node-00a3-3" && i.ApplyStatus == "cert-error" && i.TargetCertThumbprint == null);
        worker.Instances.Should().Contain(i =>
            i.Instance == "etcd-seed" && i.ApplyStatus == "applied" && i.TargetCertThumbprint == "common");
        worker.Instances.Should().Contain(i =>
            i.Instance == "etcd1" && i.ApplyStatus == "cert-error" && i.TargetCertThumbprint == "common");
        worker.Instances.Should().Contain(i =>
            i.Instance == "etcd2" && i.ApplyStatus == "unknown" && i.TargetCertThumbprint == "common");
        worker.Certs.Should().ContainSingle();
        worker.ApiClientServices.Should().Equal("adminpanel");
    }

    [Fact]
    public void ApplyStatus_AllThreeValues()
    {
        WorkersMapper.ApplyStatus(Cert("aa"), "aa").Should().Be("applied");
        WorkersMapper.ApplyStatus(Cert("aa"), "bb").Should().Be("cert-error");
        WorkersMapper.ApplyStatus(null, "aa").Should().Be("cert-error");
        WorkersMapper.ApplyStatus(Cert("aa"), null).Should().Be("unknown");
        WorkersMapper.ApplyStatus(null, null).Should().Be("unknown");
    }

    [Fact]
    public void NullSnapshot_SafeEmptyDto()
    {
        var dto = WorkersMapper.Map(null, []);

        dto.Workers.Should().ContainSingle().Which.Instances.Should().BeEmpty();
        dto.Workers[0].TargetCert.Should().BeNull();
    }
}
