using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF-интеграция POST /api/admin-panel/keys (07-api.md §2,
// 09-api-sections.md §5) на настоящем etcd фикстуры EtcdApiFixture:
// префиксы, дедупликация/порядок/метаданные, redaction секретов, error для
// не-JSON-объекта редактируемого значения, raw base64 для несекретных,
// пустой результат, валидация 400 и 503 при мёртвом etcd. Свои ключи —
// уникальные и удаляются точным DeleteAsync в finally.
[Collection(EtcdApiCollection.Name)]
public sealed class AdminPanelKeysEndpointTests(EtcdApiFixture fx)
{
    private static StringContent Json(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static string DecodeValue(JsonElement item)
        => Encoding.UTF8.GetString(Convert.FromBase64String(
            item.GetProperty("value_b64").GetString()!));

    private async Task DeleteExactAsync(string key)
    {
        var deleted = await fx.Env.Gateway.DeleteAsync(
            fx.Env.Endpoint, key, prefix: false, CancellationToken.None);
        deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
    }

    // 1. keys по префиксам: порядок по ключу, без дублей, метаданные
    // mod_revision/version из etcd, value_b64 — base64 значения.
    [Fact]
    public async Task Keys_ReturnsRequestedKeys_InOrder_NoDuplicates_WithMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var prefix = "/it-admin-keys-" + Guid.NewGuid().ToString("N")[..8] + "/";
        var keyA = prefix + "a";
        var keyB = prefix + "b";
        var putB = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, keyB, "B", null, ct);
        putB.IsSuccess.Should().BeTrue(putB.Error?.Message);
        var putA = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, keyA, "A", null, ct);
        putA.IsSuccess.Should().BeTrue(putA.Error?.Message);
        try
        {
            using var client = fx.Factory.CreateClient();
            var body = JsonSerializer.Serialize(new { prefixes = new[] { prefix, keyA } });
            using var response = await client.PostAsync("/api/admin-panel/keys", Json(body), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(responseBody);
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            items.Should().HaveCount(2);
            items.Select(i => i.GetProperty("key").GetString())
                .Should().Equal(keyA, keyB);

            var itemA = items[0];
            itemA.GetProperty("value_b64").GetString()
                .Should().Be(Convert.ToBase64String(Encoding.UTF8.GetBytes("A")));
            itemA.GetProperty("mod_revision").GetUInt64().Should().BeGreaterThan(0);
            itemA.GetProperty("version").GetUInt64().Should().BeGreaterThan(0);
            items[1].GetProperty("value_b64").GetString()
                .Should().Be(Convert.ToBase64String(Encoding.UTF8.GetBytes("B")));
        }
        finally
        {
            await DeleteExactAsync(keyA);
            await DeleteExactAsync(keyB);
        }
    }

    // 2. Redaction: серверный серт — без key_pem/client_ca_key_pem; свой серт
    // панели (clients/adminpanel) не редактируется; clients/etcdnode,
    // clients/adminpanel-extra и clients/it-other-* — без key_pem.
    [Fact]
    public async Task Keys_RedactsServerCertAndOtherClients_PreservesAdminPanelKey()
    {
        var ct = TestContext.Current.CancellationToken;
        var otherKey = "/workers/api_tls/clients/it-other-" + Guid.NewGuid().ToString("N")[..8];
        var entries = new (string Key, string Value)[]
        {
            ("/workers/api_tls/etcdnode",
                """{"cert_pem":"CERT","key_pem":"SECRET-KEY","client_ca_pem":"CA","client_ca_key_pem":"SECRET-CA-KEY","updated_unix":1,"updated_by":"etcdnode"}"""),
            ("/workers/api_tls/clients/adminpanel",
                """{"cert_pem":"PANEL-CERT","key_pem":"PANEL-KEY","updated_unix":1}"""),
            ("/workers/api_tls/clients/etcdnode",
                """{"cert_pem":"NODE-CERT","key_pem":"NODE-KEY","updated_unix":1}"""),
            ("/workers/api_tls/clients/adminpanel-extra",
                """{"cert_pem":"EXTRA-CERT","key_pem":"EXTRA-KEY","updated_unix":1}"""),
            (otherKey,
                """{"cert_pem":"OTHER-CERT","key_pem":"OTHER-KEY","updated_unix":1}"""),
        };
        try
        {
            foreach (var (key, value) in entries)
            {
                var put = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, null, ct);
                put.IsSuccess.Should().BeTrue(put.Error?.Message);
            }

            using var client = fx.Factory.CreateClient();
            var body = JsonSerializer.Serialize(
                new { prefixes = entries.Select(e => e.Key).ToArray() });
            using var response = await client.PostAsync("/api/admin-panel/keys", Json(body), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(responseBody);
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            items.Should().HaveCount(5);
            var byKey = items.ToDictionary(
                i => i.GetProperty("key").GetString()!, i => i);

            using (var server = JsonDocument.Parse(DecodeValue(byKey["/workers/api_tls/etcdnode"])))
            {
                var root = server.RootElement;
                root.TryGetProperty("key_pem", out _).Should().BeFalse();
                root.TryGetProperty("client_ca_key_pem", out _).Should().BeFalse();
                root.GetProperty("cert_pem").GetString().Should().Be("CERT");
                root.GetProperty("client_ca_pem").GetString().Should().Be("CA");
            }

            using (var panel = JsonDocument.Parse(DecodeValue(byKey["/workers/api_tls/clients/adminpanel"])))
            {
                var root = panel.RootElement;
                root.GetProperty("key_pem").GetString().Should().Be("PANEL-KEY");
                root.GetProperty("cert_pem").GetString().Should().Be("PANEL-CERT");
            }

            foreach (var (key, expectedCert) in new[]
            {
                ("/workers/api_tls/clients/etcdnode", "NODE-CERT"),
                ("/workers/api_tls/clients/adminpanel-extra", "EXTRA-CERT"),
                (otherKey, "OTHER-CERT"),
            })
            {
                using var clientDoc = JsonDocument.Parse(DecodeValue(byKey[key]));
                var root = clientDoc.RootElement;
                root.TryGetProperty("key_pem", out _).Should().BeFalse();
                root.GetProperty("cert_pem").GetString().Should().Be(expectedCert);
            }
        }
        finally
        {
            foreach (var (key, _) in entries)
                await DeleteExactAsync(key);
        }
    }

    // 2a. Индивидуальный серт managed-узла /workers/api_tls/servers/etcdnode/<name>
    // (09-api-sections.md §5): key_pem вырезается, прочие поля и метаданные
    // сохраняются; не-JSON-объект по этому префиксу — {"key","error"} без
    // значения и метаданных. Свои GUID-ключи удаляются точным DeleteExactAsync
    // в finally с ассертом отсутствия.
    [Fact]
    public async Task Keys_RedactsNodeServerCert_AndMalformedAsError()
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..16];
        var validKey = $"/workers/api_tls/servers/etcdnode/etcd-node-00a3-{tag}";
        var malformedKey = $"/workers/api_tls/servers/etcdnode/etcd-node-00a3-{tag}-bad";
        var entries = new (string Key, string Value)[]
        {
            (validKey,
                """{"cert_pem":"NODE-CERT","key_pem":"SECRET-NODE-KEY","updated_unix":101,"updated_by":"etcdnode"}"""),
            (malformedKey, "{not-json"),
        };
        try
        {
            foreach (var (key, value) in entries)
            {
                var put = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, null, ct);
                put.IsSuccess.Should().BeTrue(put.Error?.Message);
            }

            using var client = fx.Factory.CreateClient();
            var body = JsonSerializer.Serialize(
                new { prefixes = entries.Select(e => e.Key).ToArray() });
            using var response = await client.PostAsync("/api/admin-panel/keys", Json(body), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(responseBody);
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            items.Should().HaveCount(2);
            var byKey = items.ToDictionary(
                i => i.GetProperty("key").GetString()!, i => i);

            var valid = byKey[validKey];
            using (var redacted = JsonDocument.Parse(DecodeValue(valid)))
            {
                var root = redacted.RootElement;
                root.TryGetProperty("key_pem", out _).Should().BeFalse();
                root.GetProperty("cert_pem").GetString().Should().Be("NODE-CERT");
                root.GetProperty("updated_unix").GetInt64().Should().Be(101);
                root.GetProperty("updated_by").GetString().Should().Be("etcdnode");
            }
            valid.GetProperty("mod_revision").GetUInt64().Should().BeGreaterThan(0);
            valid.GetProperty("version").GetUInt64().Should().BeGreaterThan(0);

            var malformed = byKey[malformedKey];
            malformed.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
            malformed.TryGetProperty("value_b64", out _).Should().BeFalse();
            malformed.TryGetProperty("mod_revision", out _).Should().BeFalse();
            malformed.TryGetProperty("version", out _).Should().BeFalse();
        }
        finally
        {
            foreach (var (key, _) in entries)
                await DeleteExactAsync(key);
            foreach (var (key, _) in entries)
            {
                var remaining = await fx.Env.Gateway.GetAsync(
                    fx.Env.Endpoint, key, CancellationToken.None);
                remaining.IsSuccess.Should().BeTrue(remaining.Error?.Message);
                remaining.Value.Should().BeNull();
            }
        }
    }

    // 3. Редактируемое значение не-JSON-объект → элемент key/error без
    // value_b64 и метаданных; несекретный битый JSON — raw base64 без error.
    [Fact]
    public async Task Keys_MalformedRedactedValue_ReturnsErrorItem_MalformedPlainValueRaw()
    {
        var ct = TestContext.Current.CancellationToken;
        var badClientKey = "/workers/api_tls/clients/it-bad-" + Guid.NewGuid().ToString("N")[..8];
        var prefix = "/it-admin-keys-bad-" + Guid.NewGuid().ToString("N")[..8] + "/";
        var plainKey = prefix + "plain";
        var entries = new (string Key, string Value)[]
        {
            ("/workers/api_tls/etcdnode", "{not-json"),
            (badClientKey, "[1,2]"),
            (plainKey, "{not-json"),
        };
        try
        {
            foreach (var (key, value) in entries)
            {
                var put = await fx.Env.Gateway.PutAsync(fx.Env.Endpoint, key, value, null, ct);
                put.IsSuccess.Should().BeTrue(put.Error?.Message);
            }

            using var client = fx.Factory.CreateClient();
            var body = JsonSerializer.Serialize(new
            {
                prefixes = new[] { "/workers/api_tls/etcdnode", badClientKey, prefix },
            });
            using var response = await client.PostAsync("/api/admin-panel/keys", Json(body), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(responseBody);
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
            items.Should().HaveCount(3);
            var byKey = items.ToDictionary(
                i => i.GetProperty("key").GetString()!, i => i);

            foreach (var key in new[] { "/workers/api_tls/etcdnode", badClientKey })
            {
                var item = byKey[key];
                item.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
                item.TryGetProperty("value_b64", out _).Should().BeFalse();
                item.TryGetProperty("mod_revision", out _).Should().BeFalse();
                item.TryGetProperty("version", out _).Should().BeFalse();
            }

            var plain = byKey[plainKey];
            plain.GetProperty("value_b64").GetString()
                .Should().Be(Convert.ToBase64String(Encoding.UTF8.GetBytes("{not-json")));
            plain.TryGetProperty("error", out _).Should().BeFalse();
        }
        finally
        {
            foreach (var (key, _) in entries)
                await DeleteExactAsync(key);
        }
    }

    // 4. Пустой результат — 200 и {"items":[]}.
    [Fact]
    public async Task Keys_EmptyResult_200_EmptyItems()
    {
        var ct = TestContext.Current.CancellationToken;
        var prefix = "/it-admin-keys-empty-" + Guid.NewGuid().ToString("N")[..8] + "/";
        using var client = fx.Factory.CreateClient();
        var body = JsonSerializer.Serialize(new { prefixes = new[] { prefix } });

        using var response = await client.PostAsync("/api/admin-panel/keys", Json(body), ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(responseBody);
        doc.RootElement.GetProperty("items").EnumerateArray().ToArray().Should().BeEmpty();
    }

    // 5. Невалидные тела запроса — 400 ProblemDetails, не 500.
    [Fact]
    public async Task Keys_InvalidRequest_400()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fx.Factory.CreateClient();

        foreach (var requestBody in new[]
        {
            "{}",
            """{"prefixes":[]}""",
            """{"prefixes":["etcd/config"]}""",
            """{"prefixes":[""]}""",
            """{"prefixes":[null]}""",
            """{"prefixes":[123]}""",
        })
        {
            using var response = await client.PostAsync(
                "/api/admin-panel/keys", Json(requestBody), ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, requestBody);
            response.Content.Headers.ContentType?.MediaType
                .Should().Be("application/problem+json", requestBody);
        }
    }

    // 6. keys при мёртвом etcd — 503 ProblemDetails, не 500.
    [Fact]
    public async Task Keys_EtcdDown_503()
    {
        var ct = TestContext.Current.CancellationToken;
        using var dead = new EtcdNodeApiFactory { EtcdEndpoint = "http://localhost:1" };
        using var client = dead.CreateClient();

        using var response = await client.PostAsync(
            "/api/admin-panel/keys", Json("""{"prefixes":["/etcd/config"]}"""), ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }
}
