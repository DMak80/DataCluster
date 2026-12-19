using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkersMapperTests
{
    private static WorkerApiCert Cert(string thumbprint)
        => new(thumbprint, "CN=etcdnode", "CN=ca", ["etcdnode"],
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), 1, "etcdnode");

    [Fact]
    public void OnlyEtcdNode_AndApplyStatus()
    {
        var snapshot = TestSnapshots.Healthy(DateTimeOffset.UtcNow) with
        {
            WorkerCerts = [new WorkerCertEntry("etcdnode", Cert("aa"))],
            WorkerEndpoints =
            [
                new WorkerEndpoint("n1", "https://n1:8080", 1, "aa"),
                new WorkerEndpoint("n2", "https://n2:8080", 2, "bb"),
                new WorkerEndpoint("n3", "https://n3:8080", 3),
            ],
            ApiClientServices = ["adminpanel"],
        };

        var dto = WorkersMapper.Map(snapshot, [new CertCheck("etcdnode", true, null, true, false)]);

        dto.Workers.Should().ContainSingle().Which.Worker.Should().Be("etcdnode");
        var worker = dto.Workers[0];
        worker.Instances.Should().Contain(i => i.Instance == "n1" && i.ApplyStatus == "applied");
        worker.Instances.Should().Contain(i => i.Instance == "n2" && i.ApplyStatus == "pending-restart");
        worker.Instances.Should().Contain(i => i.Instance == "n3" && i.ApplyStatus == "unknown");
        worker.Certs.Should().ContainSingle();
        worker.ApiClientServices.Should().Equal("adminpanel");
    }

    [Fact]
    public void NullSnapshot_SafeEmptyDto()
    {
        var dto = WorkersMapper.Map(null, []);

        dto.Workers.Should().ContainSingle().Which.Instances.Should().BeEmpty();
        dto.Workers[0].TargetCert.Should().BeNull();
    }
}
