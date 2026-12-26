using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// POST /api/s3worker/server-cert (arch/etcdnode/07-api.md §2,
// processes/k-worker-server-cert.md §1–§3): валидация instance, делегирование
// WorkerServerCertIssuer.IssueForWorkerAsync("s3worker", …), DTO ровно из 4
// полей без утечки client_ca_key_pem, 400/503.
public class S3WorkerServerCertHandlerTests
{
    private const string Type = "s3worker";
    private const string Instance = "inst-a";
    private const string DnsA = "s3worker-0123456789abcdef";
    private const string Endpoint = "http://localhost:2379";
    private const string LeaderUrl = "http://leader:2379";
    private const ulong LeaderMemberId = 42;

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("api-tls-s3worker-handler-unit");
    private static readonly ApiTlsCaMaterial CaMaterial = new(Ca.CaPem, Ca.CaKeyPem);

    private static Stream Body(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    // Засев главного CA и фактов лидера etcd: без StatusPayload.LeaderMemberId
    // и Members с ClientUrls[0] EtcdLeaderEndpoint.ResolveAsync даст 503.
    private static FakeEtcdGateway CreateGateway(bool withCaKey = true)
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial(
                    Ca.CaPem, Ca.CaPem, Ca.CaPem, withCaKey ? Ca.CaKeyPem : null,
                    Now.ToUnixTimeSeconds(), "seed")),
        });
        gateway.StatusPayload = new EtcdStatusPayload(null, null, LeaderMemberId, null, null, null);
        gateway.Members.Add(new EtcdMember(LeaderMemberId, "leader", [], [LeaderUrl]));
        return gateway;
    }

    private static S3WorkerServerCertHandler CreateHandler(
        FakeEtcdGateway gateway, out Func<int> containerCalls)
    {
        var calls = 0;
        containerCalls = () => calls;
        var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = new WorkerServerCertIssuer(
            gateway,
            [Endpoint],
            (_, _) =>
            {
                calls++;
                return Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(
                    [new WorkerContainerInfo(Instance, DnsA)]));
            },
            new FakeTimeProvider(Now),
            logger);
        return new S3WorkerServerCertHandler(issuer);
    }

    [Fact]
    public async Task Handle_ValidInstance_DelegatesToIssuer_AndReturnsOnlyFourFields()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, out var containerCalls);

        var result = await handler.HandleAsync(Body("""{"instance":"inst-a"}"""), ct);

        result.IsSuccess.Should().BeTrue();
        containerCalls().Should().Be(1);

        var json = JsonSerializer.Serialize(result.Value);
        json.Should().NotContain("client_ca_key_pem");
        json.Should().NotContain(Ca.CaKeyPem);
        using var doc = JsonDocument.Parse(json);
        FieldNames(doc.RootElement).Should().Equal("ca_pem", "cert_pem", "key_pem", "updated_unix");
        doc.RootElement.GetProperty("ca_pem").GetString().Should().Be(Ca.CaPem);
        doc.RootElement.GetProperty("updated_unix").GetInt64().Should().BeGreaterThan(0);

        var key = EtcdDomainKeys.WorkerServerCertKey(Type, Instance);
        gateway.Store.Should().ContainKey(key);
        var material = ApiTlsJson.ParseWorkerServer(gateway.Store[key]);
        material.Should().NotBeNull();
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem, Ca.CaKeyPem);
        using var cert = X509Certificate2.CreateFromPem(material!.CertPem, material.KeyPem);
        cert.Subject.Should().Be($"CN={DnsA}");
        cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(e => e.EnumerateDnsNames())
            .Should().Equal(DnsA);
        ApiTlsValidator.IsWorkerServer(cert, ca, DnsA, Now).Should().BeTrue();
        material.UpdatedUnix.Should().Be(doc.RootElement.GetProperty("updated_unix").GetInt64());
    }

    [Fact]
    public async Task Handle_Repeat_IsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, out _);
        var body = """{"instance":"inst-a"}""";

        var first = await handler.HandleAsync(Body(body), ct);
        var second = await handler.HandleAsync(Body(body), ct);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        second.Value.CertPem.Should().Be(first.Value.CertPem);
        second.Value.KeyPem.Should().Be(first.Value.KeyPem);
        second.Value.UpdatedUnix.Should().Be(first.Value.UpdatedUnix);
        second.Value.CaPem.Should().Be(first.Value.CaPem);
    }

    [Fact]
    public async Task Handle_InvalidBody_Returns400_WithoutIssuerCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] invalidBodies =
        [
            "{}",
            """{"instance":""}""",
            """{"instance":null}""",
            """{"instance":5}""",
            "not-json",
        ];

        var gateway = CreateGateway();
        var handler = CreateHandler(gateway, out var containerCalls);
        var certKey = EtcdDomainKeys.WorkerServerCertKey(Type, Instance);
        foreach (var body in invalidBodies)
        {
            var result = await handler.HandleAsync(Body(body), ct);
            result.IsSuccess.Should().BeFalse($"тело: {body}");
            result.Error.Should().BeOfType<S3WorkerValidationException>($"тело: {body}");
        }

        containerCalls().Should().Be(0);
        gateway.Store.Should().NotContainKey(certKey);
        gateway.TxnCalls.Should().Be(0);
    }

    [Fact]
    public async Task Handle_MissingCaOrEtcdFailure_ReturnsFailed_503Mapping()
    {
        var ct = TestContext.Current.CancellationToken;
        var missingCaGateway = CreateGateway(withCaKey: false);
        var missingCaHandler = CreateHandler(missingCaGateway, out _);

        var missingCa = await missingCaHandler.HandleAsync(Body("""{"instance":"inst-a"}"""), ct);
        missingCa.IsSuccess.Should().BeFalse();
        missingCa.Error.Should().BeOfType<WorkerServerCertMissingCaException>();
        missingCa.Error!.Message.Should().NotContain(Ca.CaKeyPem);
        missingCa.Error.Message.Should().NotContain("client_ca_key_pem");

        var etcdGateway = CreateGateway();
        etcdGateway.GetError = new ApplicationException("etcd get failed");
        var etcdHandler = CreateHandler(etcdGateway, out _);

        var etcdFailure = await etcdHandler.HandleAsync(Body("""{"instance":"inst-a"}"""), ct);
        etcdFailure.IsSuccess.Should().BeFalse();
        etcdFailure.Error.Should().NotBeOfType<S3WorkerValidationException>();
        etcdFailure.Error!.Message.Should().NotContain(Ca.CaKeyPem);
        etcdFailure.Error.Message.Should().NotContain("client_ca_key_pem");
        etcdGateway.Store.Should().NotContainKey(EtcdDomainKeys.WorkerServerCertKey(Type, Instance));
    }
}
