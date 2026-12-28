using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Общий механизм инъекции текущих адресов EtcdNode в env воркеров
// (arch/etcdnode/11-workers.md §5): lease-ключи /etcd/api/<id>, порядок Ordinal,
// дедупликация, отказ по невалидным/отсутствующим URL, без etcd-seed.
public class WorkerEtcdNodeUrlsTests
{
    private const string Endpoint = EtcdDomainKeys.LocalEndpoint;

    [Fact]
    public async Task ReadAsync_ReturnsSortedUniqueHttpsUrls_FromApiKeys()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.ApiPrefix + "node-2"] =
                """{"url":"https://etcd-node-2:8080","instance":"etcd-node-2"}""",
            [EtcdDomainKeys.ApiPrefix + "node-1"] =
                """{"url":"https://etcd-node-1:8080","instance":"etcd-node-1"}""",
            [EtcdDomainKeys.ApiPrefix + "node-3"] =
                """{"url":"https://etcd-node-1:8080","instance":"duplicate"}""",
            [EtcdDomainKeys.ApiPrefix + "broken"] =
                """{"url":"http://etcd-seed:8080"}""",
            [EtcdDomainKeys.ApiPrefix] = "not-a-node",
        });

        var result = await WorkerEtcdNodeUrls.ReadAsync(gateway, [Endpoint], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Equal("https://etcd-node-1:8080", "https://etcd-node-2:8080");
        WorkerEtcdNodeUrls.Join(result.Value).Should().Be(
            "https://etcd-node-1:8080;https://etcd-node-2:8080");
        gateway.RangeRequests.Should().ContainSingle()
            .Which.Should().Be((Endpoint, EtcdDomainKeys.ApiPrefix));
    }

    [Fact]
    public async Task ReadAsync_FailsWithoutValidApiUrls_AndOnGatewayFailure()
    {
        var empty = new FakeEtcdGateway(new Dictionary<string, string>());
        (await WorkerEtcdNodeUrls.ReadAsync(empty, [Endpoint], TestContext.Current.CancellationToken))
            .IsSuccess.Should().BeFalse();

        empty.RangeError = new ApplicationException("etcd unavailable");
        (await WorkerEtcdNodeUrls.ReadAsync(empty, [Endpoint], TestContext.Current.CancellationToken))
            .IsSuccess.Should().BeFalse();
    }
}
