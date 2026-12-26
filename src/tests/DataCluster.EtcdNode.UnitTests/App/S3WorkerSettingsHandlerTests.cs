using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;

namespace DataCluster.EtcdNode.UnitTests.App;

// Обработчик трёх операций настроек секции /api/s3worker/* (arch/etcdnode/07-api.md §2,
// spec.md §3.3): валидация всех элементов до обращения к etcd, декодирование
// base64 в UTF-8, доменные границы /s3/clusters/ и /s3worker/, коды 400/503.
public class S3WorkerSettingsHandlerTests
{
    private const string ValidWriteBody =
        """{"items":[{"key":"/s3/clusters/g1/config","value_b64":"e30="},{"key":"/s3worker/leader","value_b64":""}]}""";

    private static Stream Body(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    private static S3WorkerSettingsHandler CreateHandler(FakeEtcdGateway fake)
        => new(new S3WorkerSettingsStore(fake));

    private static string[] FieldNames(JsonElement element)
        => element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Write_ValidBatch_ReturnsWritten_AndDelegatesDecodedValues()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var handler = CreateHandler(fake);

        var result = await handler.WriteAsync(Body(ValidWriteBody), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Written.Should().Be(2);
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(result.Value)))
        {
            FieldNames(doc.RootElement).Should().Equal("written");
            doc.RootElement.GetProperty("written").GetInt32().Should().Be(2);
        }

        fake.Store.Should().HaveCount(2);
        fake.Store["/s3/clusters/g1/config"].Should().Be("{}");
        fake.Store["/s3worker/leader"].Should().Be("");
        fake.TxnCalls.Should().Be(1);
        fake.RangeCalls.Should().Be(0);
    }

    [Fact]
    public async Task Write_EmptyArrayOrMissingItemsOrMalformedJson_400_WithoutEtcdCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] bodies =
        [
            """{"items":[]}""",
            "{}",
            """{"items":null}""",
            """{"items":"x"}""",
            """{"items":[null]}""",
            "not-json",
            "",
        ];
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var handler = CreateHandler(fake);

        foreach (var body in bodies)
        {
            var result = await handler.WriteAsync(Body(body), ct);
            result.IsSuccess.Should().BeFalse($"тело: {body}");
            result.Error.Should().BeOfType<S3WorkerValidationException>($"тело: {body}");
        }

        fake.TxnCalls.Should().Be(0);
        fake.RangeCalls.Should().Be(0);
        fake.Store.Should().BeEmpty();
    }

    [Fact]
    public async Task Write_AnyInvalidEntry_RejectsWholeBatch_400()
    {
        var ct = TestContext.Current.CancellationToken;
        const string validFirst = """{"key":"/s3/clusters/g1/config","value_b64":"e30="}""";
        string[] invalidSeconds =
        [
            """{"key":"/settings/x","value_b64":"e30="}""",
            """{"key":"/workers/x","value_b64":"e30="}""",
            """{"key":"/etcd/config","value_b64":"e30="}""",
            """{"key":"/s3/clusters","value_b64":"e30="}""",
            """{"key":"s3/clusters/g1/config","value_b64":"e30="}""",
            """{"key":"","value_b64":"e30="}""",
            """{"key":"/s3/clusters/g1/config","value_b64":"!!!"}""",
            """{"value_b64":"e30="}""",
            """{"key":"/s3/clusters/g1/config"}""",
            """{"key":5,"value_b64":"e30="}""",
            """{"key":"/s3/clusters/g1/config","value_b64":5}""",
        ];
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var handler = CreateHandler(fake);

        foreach (var invalid in invalidSeconds)
        {
            var result = await handler.WriteAsync(Body($"{{\"items\":[{validFirst},{invalid}]}}"), ct);
            result.IsSuccess.Should().BeFalse($"вторая запись: {invalid}");
            result.Error.Should().BeOfType<S3WorkerValidationException>($"вторая запись: {invalid}");
        }

        fake.TxnCalls.Should().Be(0);
        fake.RangeCalls.Should().Be(0);
        fake.Store.Should().BeEmpty();
    }

    [Fact]
    public async Task Write_EtcdFailure_503()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new ApplicationException("etcd txn unavailable");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { TxnError = error };
        var handler = CreateHandler(fake);

        var result = await handler.WriteAsync(Body(ValidWriteBody), ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
        result.Error.Should().NotBeOfType<S3WorkerValidationException>();
        fake.Store.Should().BeEmpty();
    }

    [Fact]
    public async Task Read_ValidPrefixes_ReturnsItemsSortedOrdinal_NoDuplicates()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/s3/clusters/g1/config"] = "{}",
            ["/s3/clusters/g1/endpoints"] = "[]",
            ["/s3worker/leader"] = "{\"leader\":true}",
            ["/settings/x"] = "outside",
        })
        {
            Revision = 7,
            Version = 3,
        };
        var handler = CreateHandler(fake);
        const string body =
            """{"prefixes":["/s3/clusters/g1/","/s3/clusters/g1/config","/s3worker/leader"]}""";

        var result = await handler.ReadAsync(Body(body), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Select(i => i.Key).Should().Equal(
            "/s3/clusters/g1/config",
            "/s3/clusters/g1/endpoints",
            "/s3worker/leader");
        result.Value.Items.Select(i => i.Key).Should().OnlyHaveUniqueItems();
        result.Value.Items.Select(i => i.ValueB64).Should().Equal(
            Convert.ToBase64String(Encoding.UTF8.GetBytes("{}")),
            Convert.ToBase64String(Encoding.UTF8.GetBytes("[]")),
            Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"leader\":true}")));
        result.Value.Items.Should().OnlyContain(i => i.ModRevision == 7UL && i.Version == 3UL);
        fake.RangeRequests.Should().OnlyContain(r => r.Endpoint == EtcdDomainKeys.LocalEndpoint);
        fake.RangeRequests.Select(r => r.Prefix).Should().OnlyHaveUniqueItems();

        var empty = await handler.ReadAsync(Body("""{"prefixes":["/s3/clusters/g2/"]}"""), ct);

        empty.IsSuccess.Should().BeTrue(empty.Error?.Message);
        empty.Value.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Read_InvalidPrefixes_400_WithoutEtcdCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] bodies =
        [
            """{"prefixes":[]}""",
            "{}",
            """{"prefixes":["/settings/"]}""",
            """{"prefixes":["/workers/"]}""",
            """{"prefixes":["/etcd/"]}""",
            """{"prefixes":["s3/clusters/g1/"]}""",
            """{"prefixes":["/s3/clusters"]}""",
            """{"prefixes":[null]}""",
            """{"prefixes":[5]}""",
            "not-json",
        ];
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var handler = CreateHandler(fake);

        foreach (var body in bodies)
        {
            var result = await handler.ReadAsync(Body(body), ct);
            result.IsSuccess.Should().BeFalse($"тело: {body}");
            result.Error.Should().BeOfType<S3WorkerValidationException>($"тело: {body}");
        }

        fake.RangeCalls.Should().Be(0);
        fake.TxnCalls.Should().Be(0);
    }

    [Fact]
    public async Task Delete_ValidPrefixes_ReturnsDeletedCount_AndExactKeyPrefixDeletesOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var seed = new Dictionary<string, string>
        {
            ["/s3/clusters/g1/config"] = "{}",
            ["/s3/clusters/g1/endpoints"] = "[]",
            ["/s3worker/leader"] = "{}",
            ["/settings/x"] = "outside",
        };
        var fake = new FakeEtcdGateway(seed);
        var handler = CreateHandler(fake);

        var batch = await handler.DeleteAsync(
            Body("""{"prefixes":["/s3/clusters/g1/config","/s3/clusters/g1/"]}"""), ct);

        batch.IsSuccess.Should().BeTrue(batch.Error?.Message);
        batch.Value.Deleted.Should().Be(2);
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(batch.Value)))
        {
            FieldNames(doc.RootElement).Should().Equal("deleted");
            doc.RootElement.GetProperty("deleted").GetInt32().Should().Be(2);
        }

        fake.Store.Should().NotContainKeys("/s3/clusters/g1/config", "/s3/clusters/g1/endpoints");
        fake.Store.Should().ContainKeys("/s3worker/leader", "/settings/x");
        fake.TxnCalls.Should().Be(1);

        var exactFake = new FakeEtcdGateway(seed);
        var exact = await CreateHandler(exactFake).DeleteAsync(
            Body("""{"prefixes":["/s3worker/leader"]}"""), ct);

        exact.IsSuccess.Should().BeTrue(exact.Error?.Message);
        exact.Value.Deleted.Should().Be(1);
        exactFake.Store.Should().NotContainKey("/s3worker/leader");
        exactFake.Store.Should().ContainKeys(
            "/s3/clusters/g1/config",
            "/s3/clusters/g1/endpoints",
            "/settings/x");
    }

    [Fact]
    public async Task Delete_InvalidPrefixes_400_AndEtcdFailure_503()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] invalidBodies =
        [
            """{"prefixes":[]}""",
            """{"prefixes":["/settings/"]}""",
            """{"prefixes":["/workers/"]}""",
            """{"prefixes":["/etcd/"]}""",
            """{"prefixes":["s3/clusters/g1/"]}""",
            """{"prefixes":[5]}""",
            "not-json",
        ];
        var fake = new FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/s3/clusters/g1/config"] = "{}",
        });
        var handler = CreateHandler(fake);

        foreach (var body in invalidBodies)
        {
            var result = await handler.DeleteAsync(Body(body), ct);
            result.IsSuccess.Should().BeFalse($"тело: {body}");
            result.Error.Should().BeOfType<S3WorkerValidationException>($"тело: {body}");
        }

        fake.RangeCalls.Should().Be(0);
        fake.TxnCalls.Should().Be(0);
        fake.Store.Should().ContainKey("/s3/clusters/g1/config");

        var error = new ApplicationException("etcd range unavailable");
        fake.RangeError = error;
        var failed = await handler.DeleteAsync(Body("""{"prefixes":["/s3/clusters/g1/"]}"""), ct);

        failed.IsSuccess.Should().BeFalse();
        failed.Error.Should().BeSameAs(error);
        failed.Error.Should().NotBeOfType<S3WorkerValidationException>();
        fake.Store.Should().ContainKey("/s3/clusters/g1/config");
    }
}
