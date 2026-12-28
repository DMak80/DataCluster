using System.Text.Json;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// Обработчик панельных POST/GET .../server-cert (arch/etcdnode/07-api.md §2,
// processes/k-worker-server-cert.md §1–§3): проверка типа, делегирование ядру
// issuance (агент сам адресует условный txn лидеру etcd), ответ только с
// фактами по контейнерам; клейм /etcd/leader не гейт запроса.
public class WorkerServerCertHandlerTests
{
    private const string Type = "s3worker";
    private const string InstanceA = "inst-a";
    private const string InstanceB = "inst-b";
    private const string DnsA = "s3worker-0123456789abcdef";
    private const string DnsB = "s3worker-fedcba9876543210";
    private const string Endpoint = "http://local:2379";
    private const string Leader = "http://leader:2379";
    private const long StoredUpdatedUnix = 100;

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("api-tls-handler-unit");
    private static readonly ApiTlsCaMaterial CaMaterial = new(Ca.CaPem, Ca.CaKeyPem);
    private static readonly IReadOnlyCollection<string> RegisteredTypes = ["etcdnode", "s3worker"];

    private static FakeEtcdGateway CreateGateway()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial(
                    Ca.CaPem, Ca.CaPem, Ca.CaPem, Ca.CaKeyPem, Now.ToUnixTimeSeconds(), "test")),
        });
        gateway.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, 42, null, null, null));
        gateway.Members.Add(new EtcdMember(42, "leader", [], [Leader]));
        return gateway;
    }

    private static void StoreValidCert(FakeEtcdGateway gateway, string instance, string dnsName, long updatedUnix)
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, dnsName, Now);
        gateway.Store[EtcdDomainKeys.WorkerServerCertKey(Type, instance)] =
            ApiTlsJson.SerializeWorkerServer(
                new ApiTlsWorkerServerMaterial(certPem, keyPem, updatedUnix, "etcdnode"));
    }

    private static WorkerServerCertHandler CreateHandler(
        FakeEtcdGateway gateway,
        IReadOnlyList<WorkerContainerInfo> containers,
        out Func<int> containerCalls,
        out CapturingLogger<WorkerServerCertIssuer> logger)
    {
        var calls = 0;
        containerCalls = () => calls;
        logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = new WorkerServerCertIssuer(
            gateway,
            [Endpoint],
            (_, _) =>
            {
                calls++;
                return Task.FromResult(
                    Result<IReadOnlyList<WorkerContainerInfo>>.Success(containers));
            },
            new FixedTimeProvider(Now),
            logger);
        return new WorkerServerCertHandler(issuer, RegisteredTypes);
    }

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task GenerateAsync_UnknownType_ReturnsUnknownTypeException()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, [new(InstanceA, DnsA)],
            out var containerCalls, out _);

        var result = await handler.GenerateAsync("unknown", ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<WorkerServerCertUnknownTypeException>();
        gateway.GetCalls.Should().Be(0);
        containerCalls().Should().Be(0);
    }

    [Fact]
    public async Task GenerateAsync_WithoutLeaderClaim_ResolvesEtcdLeaderAndWritesTxnThere()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, [new(InstanceA, DnsA)],
            out _, out _);

        var result = await handler.GenerateAsync(Type, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Generated.Should().BeTrue();
        gateway.TxnEndpoints.Should().NotBeEmpty().And.OnlyContain(e => e == Leader);
        gateway.PutEndpoints.Should().BeEmpty("все мутации идут условным txn на лидер etcd");
    }

    [Fact]
    public async Task GenerateAsync_EtcdLeaderUnknown_ReturnsFailedNotNonLeader()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        gateway.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, null, null, null, null));
        var handler = CreateHandler(gateway, [new(InstanceA, DnsA)],
            out var containerCalls, out _);

        var result = await handler.GenerateAsync(Type, ct);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("etcd has no leader");
        gateway.TxnEndpoints.Should().BeEmpty();
        containerCalls().Should().Be(0);
    }

    [Fact]
    public async Task GenerateAsync_Leader_DelegatesToIssuer_AndReturnsItemsOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        StoreValidCert(gateway, InstanceB, DnsB, StoredUpdatedUnix);
        var expectedUnixA = Now.ToUnixTimeSeconds();
        var handler = CreateHandler(gateway, [new(InstanceA, DnsA), new(InstanceB, DnsB)],
            out var containerCalls, out _);

        var result = await handler.GenerateAsync(Type, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        containerCalls().Should().Be(1);
        var response = result.Value;
        response.Type.Should().Be(Type);
        response.Generated.Should().BeTrue();
        response.Items.Select(i => i.Instance).Should().Equal(InstanceA, InstanceB);
        response.Items[0].Generated.Should().BeTrue();
        response.Items[0].UpdatedUnix.Should().Be(expectedUnixA);
        response.Items[1].Generated.Should().BeFalse();
        response.Items[1].UpdatedUnix.Should().Be(StoredUpdatedUnix);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(response));
        FieldNames(doc.RootElement).Should().Equal("generated", "items", "type");
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
        items.Should().HaveCount(2);
        foreach (var item in items)
            FieldNames(item).Should().Equal("generated", "instance", "updated_unix");
        items[0].GetProperty("updated_unix").GetInt64().Should().Be(expectedUnixA);
        items[1].GetProperty("updated_unix").GetInt64().Should().Be(StoredUpdatedUnix);
    }

    [Fact]
    public async Task GetAsync_NotGeneratedItem_OmitsUpdatedUnix()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, [new(InstanceA, DnsA)],
            out _, out _);

        var result = await handler.GetAsync(Type, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var response = result.Value;
        response.Type.Should().Be(Type);
        response.Generated.Should().BeFalse();
        response.Items.Should().ContainSingle();
        response.Items[0].Instance.Should().Be(InstanceA);
        response.Items[0].Generated.Should().BeFalse();
        response.Items[0].UpdatedUnix.Should().BeNull();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(response));
        var item = doc.RootElement.GetProperty("items").EnumerateArray().Single();
        FieldNames(item).Should().Equal("generated", "instance");
    }

    [Fact]
    public async Task GetAsync_UnknownTypeAndEtcdError()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, [new(InstanceA, DnsA)],
            out var containerCalls, out _);

        var unknown = await handler.GetAsync("unknown", ct);
        unknown.IsSuccess.Should().BeFalse();
        unknown.Error.Should().BeOfType<WorkerServerCertUnknownTypeException>();
        gateway.GetCalls.Should().Be(0);
        containerCalls().Should().Be(0);

        gateway.GetError = new InvalidOperationException("etcd unavailable");
        var failed = await handler.GetAsync(Type, ct);
        failed.IsSuccess.Should().BeFalse();
        failed.Error.Should().BeOfType<InvalidOperationException>();
        failed.Error!.Message.Should().Be("etcd unavailable");
    }

    [Fact]
    public async Task GetAsync_EmptyItems_ReturnsGeneratedTrue()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, [], out _, out _);

        var result = await handler.GetAsync(Type, ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Type.Should().Be(Type);
        result.Value.Generated.Should().BeTrue();
        result.Value.Items.Should().BeEmpty();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
