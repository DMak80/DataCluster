using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// Живой контур EtcdNode (3 узла, auth etcd, mTLS-грань): операция
// PUT /api/admin-panel/workers/{type}/count (arch/etcdnode/07-api.md §2,
// 00-etcd-contract.md §2/§6.2, 09-api-sections.md §2/§6).
// Канал — серт CN adminpanel, выпущенный от API-CA контура фикстуры;
// контейнеры/тома/сеть и телеметрия — в EtcdNodeEnvironment.DisposeAsync.
// Общие ключи (/etcd/config, /workers/counts/s3worker) удаляются в finally
// каждого теста с ассертом чистоты; GUID-префиксов нет (ключи канонические).
[Collection(EtcdNodeCollection.Name)]
public sealed class WorkerCountEndpointTests(EtcdNodeEnvironment env)
{
    private const string Node = "node1";
    private const string CountPath = "/api/admin-panel/workers/{0}/count";

    private sealed record WorkerCountResponse(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("count")] int Count);

    private HttpClient ClientForCn(string cn)
    {
        var (certPem, keyPem) = TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, cn);
        return env.CreateApiClientWithCert(Node, certPem, keyPem);
    }

    private static StringContent Json(string json)
        => new(json, Encoding.UTF8, "application/json");

    private static WorkerCountResponse ParseResponse(string body)
        => JsonSerializer.Deserialize<WorkerCountResponse>(body)
           ?? throw new InvalidOperationException($"cannot deserialize worker count response: {body}");

    // Короткий поллинг до 30 с с шагом 1 с без фиксированного sleep:
    // ожидаемое состояние etcd после записи (или отсутствие ключа).
    private async Task<Kv?> WaitForValueAsync(string key, string? expected, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        Kv? current = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var got = await env.GetAsync(key);
            got.IsSuccess.Should().BeTrue(got.Error?.Message);
            current = got.Value;
            if (current?.Value == expected)
                return current;
            await Task.Delay(1000, ct);
        }

        return current;
    }

    private async Task<EtcdConfigJson.EtcdConfig?> WaitForConfigAsync(int nodes, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        EtcdConfigJson.EtcdConfig? current = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var got = await env.GetAsync(EtcdDomainKeys.ConfigKey);
            got.IsSuccess.Should().BeTrue(got.Error?.Message);
            current = got.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;
            if (current is not null && current.Nodes == nodes && current.CreatedUnix > 0)
                return current;
            await Task.Delay(1000, ct);
        }

        return current;
    }

    // 1. CN adminpanel, PUT .../workers/etcdnode/count → 200, отображение на
    // /etcd/config с сохранением created_unix; отдельный ключ не пишется.
    [Fact]
    public async Task AdminPanelCert_PutWorkersEtcdnodeCount_200_UpdatesEtcdConfig_PreservesCreatedUnix()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientForCn("adminpanel");
        var path = string.Format(CountPath, "etcdnode");
        long createdUnix = 0;
        try
        {
            using var first = await client.PutAsync(path, Json("""{"count":3}"""), ct);
            var firstBody = await first.Content.ReadAsStringAsync(ct);
            first.StatusCode.Should().Be(HttpStatusCode.OK, firstBody);
            ParseResponse(firstBody).Should().Be(new WorkerCountResponse("etcdnode", 3));

            var config3 = await WaitForConfigAsync(3, ct);
            config3.Should().NotBeNull("/etcd/config must be updated by PUT .../etcdnode/count");
            config3!.Nodes.Should().Be(3, "/etcd/config nodes must be 3 after PUT .../etcdnode/count");
            createdUnix = config3!.CreatedUnix;
            createdUnix.Should().BeGreaterThan(0);

            using var second = await client.PutAsync(path, Json("""{"count":2}"""), ct);
            var secondBody = await second.Content.ReadAsStringAsync(ct);
            second.StatusCode.Should().Be(HttpStatusCode.OK, secondBody);
            ParseResponse(secondBody).Should().Be(new WorkerCountResponse("etcdnode", 2));

            var config2 = await WaitForConfigAsync(2, ct);
            config2.Should().NotBeNull("/etcd/config must be updated by the second PUT");
            config2!.Nodes.Should().Be(2, "/etcd/config nodes must be 2 after the second PUT");
            config2!.CreatedUnix.Should().Be(createdUnix, "created_unix is preserved by RMW");

            var separate = await env.GetAsync(WorkerCountKeys.CountKey("etcdnode"));
            separate.IsSuccess.Should().BeTrue(separate.Error?.Message);
            separate.Value.Should().BeNull("etcdnode count is stored only in /etcd/config (§6.2)");
        }
        finally
        {
            var deleted = await env.Gateway.DeleteAsync(
                env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, CancellationToken.None);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            var remaining = await WaitForValueAsync(EtcdDomainKeys.ConfigKey, null, CancellationToken.None);
            remaining.Should().BeNull($"{EtcdDomainKeys.ConfigKey} must be cleaned up");
        }
    }

    // 2. CN adminpanel, PUT .../workers/s3worker/count → 200, RMW ключа
    // /workers/counts/s3worker (ключ один, чистка в finally с ассертом).
    [Fact]
    public async Task AdminPanelCert_PutWorkersS3WorkerCount_200_WritesCountKey_Rmw()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientForCn("adminpanel");
        var path = string.Format(CountPath, "s3worker");
        var key = WorkerCountKeys.CountKey("s3worker");
        try
        {
            using var first = await client.PutAsync(path, Json("""{"count":2}"""), ct);
            var firstBody = await first.Content.ReadAsStringAsync(ct);
            first.StatusCode.Should().Be(HttpStatusCode.OK, firstBody);
            ParseResponse(firstBody).Should().Be(new WorkerCountResponse("s3worker", 2));

            var stored2 = await WaitForValueAsync(key, "2", ct);
            stored2.Should().NotBeNull($"{key} must be written by RMW");
            stored2!.Value.Should().Be("2", $"{key} must be 2 after the first PUT");

            using var second = await client.PutAsync(path, Json("""{"count":0}"""), ct);
            var secondBody = await second.Content.ReadAsStringAsync(ct);
            second.StatusCode.Should().Be(HttpStatusCode.OK, secondBody);
            ParseResponse(secondBody).Should().Be(new WorkerCountResponse("s3worker", 0));

            var stored0 = await WaitForValueAsync(key, "0", ct);
            stored0.Should().NotBeNull($"{key} must be updated to 0 by RMW");
            WorkerCountKeys.TryParseCount(stored0!.Value, out var parsed).Should().BeTrue();
            parsed.Should().Be(0);
        }
        finally
        {
            var deleted = await env.Gateway.DeleteAsync(
                env.Endpoint, key, prefix: false, CancellationToken.None);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            var remaining = await WaitForValueAsync(key, null, CancellationToken.None);
            remaining.Should().BeNull($"{key} must be cleaned up");
        }
    }

    // 3. Невалидное тело → 400, неизвестный тип → 404; ни один ключ не создан.
    [Fact]
    public async Task AdminPanelCert_PutWorkersCount_InvalidBody_400_UnknownType_404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientForCn("adminpanel");
        foreach (var body in new[] { """{"count":-1}""", """{"count":1.5}""", "{}", "not-json" })
        {
            using var response = await client.PutAsync(
                string.Format(CountPath, "s3worker"), Json(body), ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"body: {body}");
        }

        using var unknown = await client.PutAsync(
            string.Format(CountPath, "unknown"), Json("""{"count":1}"""), ct);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "unknown worker type is not registered (processes/enums.md §9)");

        foreach (var key in new[]
                 {
                     WorkerCountKeys.CountKey("s3worker"),
                     WorkerCountKeys.CountKey("etcdnode"),
                     EtcdDomainKeys.ConfigKey,
                 })
        {
            var remaining = await WaitForValueAsync(key, null, ct);
            remaining.Should().BeNull($"{key} must not be created by rejected requests");
        }
    }

    // 4. Чужой CN → 403, отсутствие серта → 401 (09-api-sections.md §2/§6).
    [Fact]
    public async Task ForeignCn_403_NoCert_401_OnWorkersCountPut()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = string.Format(CountPath, "s3worker");
        using var etcdNode = ClientForCn("etcdnode");
        using var s3worker = ClientForCn("s3worker");
        using var anonymous = env.CreateApiClient(Node, withClientCert: false);

        using var foreignEtcdNode = await etcdNode.PutAsync(path, Json("""{"count":1}"""), ct);
        using var foreignS3Worker = await s3worker.PutAsync(path, Json("""{"count":1}"""), ct);
        using var noCert = await anonymous.PutAsync(path, Json("""{"count":1}"""), ct);

        foreignEtcdNode.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "CN etcdnode is accepted only by /api/etcd/*");
        foreignS3Worker.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "CN s3worker is accepted only by /api/s3worker/*");
        noCert.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "closed /api/* requires a client certificate");

        foreach (var key in new[] { WorkerCountKeys.CountKey("s3worker"), EtcdDomainKeys.ConfigKey })
        {
            var remaining = await WaitForValueAsync(key, null, ct);
            remaining.Should().BeNull($"{key} must not be created by rejected requests");
        }
    }
}
