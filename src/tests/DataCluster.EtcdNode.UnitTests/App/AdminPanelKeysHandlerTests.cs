using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// POST /api/admin-panel/keys (arch/etcdnode/07-api.md §2, 09-api-sections.md §5):
// валидация префиксов → фильтр политики → чтение локального etcd через
// gateway → дедупликация/порядок Ordinal → redaction секретов по JSON-полям →
// элементы value_b64/mod_revision/version либо error.
public class AdminPanelKeysHandlerTests
{
    private static AdminPanelKeysRequest Req(params string?[]? prefixes)
        => new(prefixes?.Select(p => p is null ? default : JsonSerializer.SerializeToElement(p)).ToArray());

    private static Dictionary<string, string> Store(params (string Key, string Value)[] entries)
    {
        var store = new Dictionary<string, string>();
        foreach (var (key, value) in entries)
            store[key] = value;
        return store;
    }

    private static JsonDocument Decode(AdminPanelKeyItem item)
    {
        item.Error.Should().BeNull();
        item.ValueB64.Should().NotBeNull();
        return JsonDocument.Parse(Convert.FromBase64String(item.ValueB64!));
    }

    [Fact]
    public async Task Handle_ReadsRequestedPrefixes_ReturnsSortedDeduplicatedItemsWithMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/etcd/config", "{\"nodes\":2,\"created_unix\":1}"),
            ("/etcd/other", "x"));
        var fake = new FakeEtcdGateway(store) { Revision = 42, Version = 7 };
        var handler = new AdminPanelKeysHandler(fake, AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/etcd/", "/etcd/config"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        result.Value.Items.Select(i => i.Key).Should().Equal("/etcd/config", "/etcd/other");
        var config = result.Value.Items[0];
        config.ValueB64.Should().Be(
            Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"nodes\":2,\"created_unix\":1}")));
        config.ModRevision.Should().Be(42UL);
        config.Version.Should().Be(7UL);
        config.Error.Should().BeNull();
        var other = result.Value.Items[1];
        other.ValueB64.Should().Be(Convert.ToBase64String(Encoding.UTF8.GetBytes("x")));
        other.ModRevision.Should().Be(42UL);
        other.Version.Should().Be(7UL);
        other.Error.Should().BeNull();
        fake.RangeCalls.Should().Be(2);
        fake.RangeRequests.Should().HaveCount(2);
        fake.RangeRequests[0].Endpoint.Should().Be(EtcdDomainKeys.LocalEndpoint);
        fake.RangeRequests[0].Prefix.Should().Be("/etcd/");
        fake.RangeRequests[1].Endpoint.Should().Be(EtcdDomainKeys.LocalEndpoint);
        fake.RangeRequests[1].Prefix.Should().Be("/etcd/config");
    }

    [Fact]
    public async Task Handle_EmptyOrInvalidPrefixes_ReturnsValidationFailure_WithoutReadingEtcd()
    {
        var ct = TestContext.Current.CancellationToken;
        AdminPanelKeysRequest[] invalid =
        [
            Req(null),
            Req(),
            Req(""),
            Req("etcd/config"),
            Req("/etcd", null),
            Req("/etcd", "x"),
            new AdminPanelKeysRequest([JsonSerializer.SerializeToElement(123)]),
        ];
        foreach (var request in invalid)
        {
            var fake = new FakeEtcdGateway(Store(("/etcd/config", "x")));
            var handler = new AdminPanelKeysHandler(fake, AdminPanelKeyPolicy.AllowAll);

            var result = await handler.HandleAsync(request, ct);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().BeOfType<AdminPanelKeysValidationException>();
            fake.RangeCalls.Should().Be(0);
        }
    }

    [Fact]
    public async Task Handle_RedactsServerCertSecrets_KeepsCertAndClientCa()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(("/workers/api_tls/etcdnode",
            "{\"cert_pem\":\"CERT\",\"key_pem\":\"SECRET-KEY\",\"client_ca_pem\":\"CA\",\"client_ca_key_pem\":\"SECRET-CA-KEY\",\"updated_unix\":1,\"updated_by\":\"etcdnode\"}"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/workers/api_tls/etcdnode"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().ContainSingle();
        var item = result.Value.Items[0];
        using var doc = Decode(item);
        var root = doc.RootElement;
        root.TryGetProperty("key_pem", out _).Should().BeFalse();
        root.TryGetProperty("client_ca_key_pem", out _).Should().BeFalse();
        root.GetProperty("cert_pem").GetString().Should().Be("CERT");
        root.GetProperty("client_ca_pem").GetString().Should().Be("CA");
        root.GetProperty("updated_unix").GetInt64().Should().Be(1);
        root.GetProperty("updated_by").GetString().Should().Be("etcdnode");
    }

    [Fact]
    public async Task Handle_RedactsNodeAndWorkerTypeServerCerts_KeepsPublicFields()
    {
        var ct = TestContext.Current.CancellationToken;
        // Оба префикса серверных сертов (/workers/api_tls/servers/etcdnode/<name>
        // и /workers/api_tls/servers/<type>) редактируются по полю key_pem.
        const string nodeKey = "/workers/api_tls/servers/etcdnode/etcd-node-00a3-7f3c9a21b4e60d58";
        const string workerKey = "/workers/api_tls/servers/s3worker";
        var store = Store(
            (nodeKey,
                "{\"cert_pem\":\"NODE-CERT\",\"key_pem\":\"SECRET-NODE-KEY\",\"updated_unix\":101,\"updated_by\":\"etcdnode\"}"),
            (workerKey,
                "{\"cert_pem\":\"WORKER-CERT\",\"key_pem\":\"SECRET-WORKER-KEY\",\"updated_unix\":202,\"updated_by\":\"adminpanel\"}"));
        var fake = new FakeEtcdGateway(store) { Revision = 42, Version = 7 };
        var handler = new AdminPanelKeysHandler(fake, AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/workers/api_tls/servers/"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        result.Value.Items.Select(i => i.Key).Should().Equal(nodeKey, workerKey);
        foreach (var item in result.Value.Items)
        {
            using var doc = Decode(item);
            var root = doc.RootElement;
            root.TryGetProperty("key_pem", out _).Should().BeFalse();
            item.ModRevision.Should().Be(42UL);
            item.Version.Should().Be(7UL);
        }

        using (var node = Decode(result.Value.Items[0]))
        {
            node.RootElement.GetProperty("cert_pem").GetString().Should().Be("NODE-CERT");
            node.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(101);
            node.RootElement.GetProperty("updated_by").GetString().Should().Be("etcdnode");
        }

        using (var worker = Decode(result.Value.Items[1]))
        {
            worker.RootElement.GetProperty("cert_pem").GetString().Should().Be("WORKER-CERT");
            worker.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(202);
            worker.RootElement.GetProperty("updated_by").GetString().Should().Be("adminpanel");
        }

        var json = JsonSerializer.Serialize(result.Value);
        json.Should().NotContain("SECRET-NODE-KEY");
        json.Should().NotContain("SECRET-WORKER-KEY");
    }

    [Fact]
    public async Task Handle_MalformedNodeServerCert_ReturnsErrorItem_WithoutValue()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/workers/api_tls/servers/etcdnode/etcd-node-00a3-7f3c9a21b4e60d58", "{not-json"),
            ("/workers/api_tls/servers/etcdnode/etcd-node-7f3c9a21b4e60d58", "[1,2]"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/workers/api_tls/servers/etcdnode/"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        foreach (var item in result.Value.Items)
        {
            item.Error.Should().Be("value is not a JSON object; redaction required");
            item.ValueB64.Should().BeNull();
            item.ModRevision.Should().BeNull();
            item.Version.Should().BeNull();
        }

        var json = JsonSerializer.Serialize(result.Value);
        json.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("{not-json")));
        json.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("[1,2]")));
        json.Should().NotContain("{not-json");
        json.Should().NotContain("[1,2]");
    }

    [Fact]
    public async Task Handle_RedactsOtherClientKey_ButNotAdminPanelOwn()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/workers/api_tls/clients/adminpanel",
                "{\"cert_pem\":\"PANEL-CERT\",\"key_pem\":\"PANEL-KEY\"}"),
            ("/workers/api_tls/clients/adminpanel-extra",
                "{\"cert_pem\":\"EXTRA-CERT\",\"key_pem\":\"EXTRA-KEY\"}"),
            ("/workers/api_tls/clients/etcdnode",
                "{\"cert_pem\":\"NODE-CERT\",\"key_pem\":\"NODE-KEY\"}"),
            ("/workers/api_tls/clients/other",
                "{\"cert_pem\":\"OTHER-CERT\",\"key_pem\":\"OTHER-KEY\"}"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/workers/api_tls/clients/"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(4);
        AdminPanelKeyItem Item(string key) => result.Value.Items.Single(i => i.Key == key);

        using (var own = Decode(Item("/workers/api_tls/clients/adminpanel")))
        {
            own.RootElement.GetProperty("key_pem").GetString().Should().Be("PANEL-KEY");
            own.RootElement.GetProperty("cert_pem").GetString().Should().Be("PANEL-CERT");
        }

        foreach (var (key, cert) in new[]
                 {
                     ("/workers/api_tls/clients/adminpanel-extra", "EXTRA-CERT"),
                     ("/workers/api_tls/clients/etcdnode", "NODE-CERT"),
                     ("/workers/api_tls/clients/other", "OTHER-CERT"),
                 })
        {
            using var doc = Decode(Item(key));
            doc.RootElement.TryGetProperty("key_pem", out _).Should().BeFalse();
            doc.RootElement.GetProperty("cert_pem").GetString().Should().Be(cert);
        }
    }

    [Fact]
    public async Task Handle_MalformedSecretBearingValue_ReturnsErrorItem_WithoutValue()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/workers/api_tls/etcdnode", "{not-json"),
            ("/workers/api_tls/clients/other", "[1,2]"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(
            Req("/workers/api_tls/etcdnode", "/workers/api_tls/clients/other"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        foreach (var item in result.Value.Items)
        {
            item.Error.Should().Be("value is not a JSON object; redaction required");
            item.ValueB64.Should().BeNull();
            item.ModRevision.Should().BeNull();
            item.Version.Should().BeNull();
        }

        var json = JsonSerializer.Serialize(result.Value);
        json.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("{not-json")));
        json.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("[1,2]")));
        json.Should().NotContain("{not-json");
        json.Should().NotContain("[1,2]");
    }

    [Fact]
    public async Task Handle_MalformedNonSecretValue_ReturnsRawValueBase64()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(("/etcd/config", "{not-json"));
        var fake = new FakeEtcdGateway(store);
        var handler = new AdminPanelKeysHandler(fake, AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/etcd/config"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().ContainSingle();
        var item = result.Value.Items[0];
        item.Key.Should().Be("/etcd/config");
        item.ValueB64.Should().Be(Convert.ToBase64String(Encoding.UTF8.GetBytes("{not-json")));
        item.Error.Should().BeNull();
        item.ModRevision.Should().Be(fake.Revision);
        item.Version.Should().Be(fake.Version);
    }

    [Fact]
    public async Task Handle_AllowedPrefixPolicy_FiltersRequestedPrefixes()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/etcd/config", "x"),
            ("/settings/docker/network", "net"));
        var fake = new FakeEtcdGateway(store);
        var handler = new AdminPanelKeysHandler(fake, new AdminPanelKeyPolicy(["/etcd/"]));

        var first = await handler.HandleAsync(
            Req("/etcd/config", "/settings/docker/network"), ct);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        first.Value.Items.Should().ContainSingle();
        first.Value.Items[0].Key.Should().Be("/etcd/config");
        fake.RangeCalls.Should().Be(1);
        fake.RangeRequests.Should().ContainSingle();
        fake.RangeRequests[0].Endpoint.Should().Be(EtcdDomainKeys.LocalEndpoint);
        fake.RangeRequests[0].Prefix.Should().Be("/etcd/config");

        var second = await handler.HandleAsync(Req("/settings/docker/network"), ct);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        second.Value.Items.Should().BeEmpty();
        fake.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task Handle_NoMatchingKeys_ReturnsSuccessEmptyItems()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        var handler = new AdminPanelKeysHandler(fake, AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/etcd/config"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().BeEmpty();
        fake.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task Handle_GatewayFailure_ReturnsFailedWithSameError()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdUnreachableException("etcd down");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { RangeError = error };
        var handler = new AdminPanelKeysHandler(fake, AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/etcd/config"), ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    [Fact]
    public async Task Handle_RedactsAllWorkerServerCertKeys_KeepsCertAndUpdatedUnix()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/workers/api_tls/servers/s3worker/inst-a",
                "{\"cert_pem\":\"W-CERT-A\",\"key_pem\":\"W-SECRET-A\",\"updated_unix\":17,\"updated_by\":\"etcdnode\"}"),
            ("/workers/api_tls/servers/s3worker/inst-b",
                "{\"cert_pem\":\"W-CERT-B\",\"key_pem\":\"W-SECRET-B\",\"updated_unix\":18,\"updated_by\":\"etcdnode\"}"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/workers/api_tls/servers/"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        foreach (var (item, cert, updatedUnix) in new[]
                 {
                     (result.Value.Items[0], "W-CERT-A", 17L),
                     (result.Value.Items[1], "W-CERT-B", 18L),
                 })
        {
            item.Error.Should().BeNull();
            var b64 = item.ValueB64;
            b64.Should().NotBeNull();
            b64.Should().NotContain("W-SECRET-A");
            b64.Should().NotContain("W-SECRET-B");
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64!));
            decoded.Should().NotContain("W-SECRET-A");
            decoded.Should().NotContain("W-SECRET-B");
            using var doc = Decode(item);
            doc.RootElement.TryGetProperty("key_pem", out _).Should().BeFalse();
            doc.RootElement.GetProperty("cert_pem").GetString().Should().Be(cert);
            doc.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(updatedUnix);
            doc.RootElement.GetProperty("updated_by").GetString().Should().Be("etcdnode");
        }
    }

    [Fact]
    public async Task Handle_WorkerServerCertBrokenJson_ReturnsErrorItemWithoutValue()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/workers/api_tls/servers/s3worker/inst-b", "\"not-json\""),
            ("/workers/api_tls/servers/s3worker/inst-c", "[1,2]"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/workers/api_tls/servers/"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        foreach (var item in result.Value.Items)
        {
            item.ValueB64.Should().BeNull();
            item.ModRevision.Should().BeNull();
            item.Version.Should().BeNull();
            item.Error.Should().Be("value is not a JSON object; redaction required");
            item.Error.Should().NotContain("not-json");
        }

        var json = JsonSerializer.Serialize(result.Value);
        json.Should().NotContain("not-json");
        json.Should().NotContain("[1,2]");
    }

    [Fact]
    public async Task Handle_RedactsS3WorkerEtcdBackupPair()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = Store(
            ("/settings/s3worker/etcd-backup/accesskey", "it-ak-redaction"),
            ("/settings/s3worker/etcd-backup/secretkey", "it-sk-redaction"));
        var handler = new AdminPanelKeysHandler(new FakeEtcdGateway(store), AdminPanelKeyPolicy.AllowAll);

        var result = await handler.HandleAsync(Req("/settings/s3worker/etcd-backup/"), ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Items.Should().HaveCount(2);
        foreach (var item in result.Value.Items)
        {
            item.ValueB64.Should().BeNull();
            item.ModRevision.Should().BeNull();
            item.Version.Should().BeNull();
            item.Error.Should().Be("value is redacted");
        }

        var json = JsonSerializer.Serialize(result.Value);
        json.Should().NotContain("it-ak-redaction");
        json.Should().NotContain("it-sk-redaction");
        json.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("it-ak-redaction")));
        json.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("it-sk-redaction")));
    }
}
