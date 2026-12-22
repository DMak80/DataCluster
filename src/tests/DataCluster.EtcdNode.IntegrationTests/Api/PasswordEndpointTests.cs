using System.Net;
using System.Text;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// Операция password НА ЖИВОМ узле (задача 9 п.3; 10-etcd-auth.md §5): коды
// 200/409/400/401/403 на настоящей mTLS-грани агента и отсутствие пароля в
// ответах. Узел — фикстура общего контура (EtcdNodeCollection): auth включён
// харнессом, пароль раздан (тот же пароль — идемпотентный повтор 200).
// Сценарии не меняют состояние стора пароля (409/400/401/403 — без изменения).
[Collection(EtcdNodeCollection.Name)]
public sealed class PasswordEndpointTests(EtcdNodeEnvironment env)
{
    private const string Node = "node1";

    private static StringContent Body(string password) => new(
        $$"""{"password":{{System.Text.Json.JsonSerializer.Serialize(password)}}}""",
        Encoding.UTF8, "application/json");

    [Fact]
    public async Task SamePassword_200_Idempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = env.CreateEtcdNodeApiClient(Node);
        using var response = await client.PostAsync("/api/etcd/password", Body(EtcdNodeEnvironment.TestPassword), ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, "the fixture password is accepted idempotently");
        var body = await response.Content.ReadAsStringAsync(ct);
        body.Should().NotContain(EtcdNodeEnvironment.TestPassword, "the password is absent from the response");
    }

    [Fact]
    public async Task DifferentPassword_409()
    {
        var ct = TestContext.Current.CancellationToken;
        const string other = "it-different-pw-c41b86";
        using var client = env.CreateEtcdNodeApiClient(Node);
        using var response = await client.PostAsync("/api/etcd/password", Body(other), ct);
        response.StatusCode.Should().Be(HttpStatusCode.Conflict, "a different password is rejected without change");
        var body = await response.Content.ReadAsStringAsync(ct);
        body.Should().NotContain(other, "the password is absent from the response");
        body.Should().NotContain(EtcdNodeEnvironment.TestPassword, "the password is absent from the response");
    }

    [Fact]
    public async Task EmptyPassword_400()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = env.CreateEtcdNodeApiClient(Node);
        using var response = await client.PostAsync("/api/etcd/password", Body(""), ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, "an empty password is rejected");
    }

    [Fact]
    public async Task NoClientCert_401()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = env.CreateApiClient(Node, withClientCert: false);
        using var response = await client.PostAsync("/api/etcd/password", Body(EtcdNodeEnvironment.TestPassword), ct);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "closed /api/* requires a client certificate");
    }

    [Fact]
    public async Task PanelCert_403()
    {
        var ct = TestContext.Current.CancellationToken;
        // Серт фикстуры CN panel (EtcdNodeEnvironment): секция /api/etcd/*
        // принимает CN etcdnode только — 403 (09-api-sections.md §2/§4).
        using var client = env.CreateApiClient(Node);
        using var response = await client.PostAsync("/api/etcd/password", Body(EtcdNodeEnvironment.TestPassword), ct);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN 'panel' is not accepted by /api/etcd/*");
    }

    [Fact]
    public async Task ForeignCn_403()
    {
        var ct = TestContext.Current.CancellationToken;
        // Иной CN через TestPki (подписан CA контура, но чужой секции).
        var (certPem, keyPem) = Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel");
        using var client = env.CreateApiClientWithCert(Node, certPem, keyPem);
        using var response = await client.PostAsync("/api/etcd/password", Body(EtcdNodeEnvironment.TestPassword), ct);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, "CN 'adminpanel' is not accepted by /api/etcd/*");
    }
}