using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// Харнесс в роли seed (спека §6.1): etcd фикстуры EtcdApiFixture поднят
// с аутентификацией; анонимный запрос отклоняется, креды root работают.
[Collection(EtcdApiCollection.Name)]
public sealed class HarnessSeedTests(EtcdApiFixture fx)
{
    [Fact]
    public async Task HarnessSeed_EnablesAuth_AnonymousRejected_CredentialsAccepted()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var anonymous = new EtcdGateway(http);
        var denied = await anonymous.RangeAsync(fx.Env.Endpoint, "/", ct);
        denied.IsSuccess.Should().BeFalse("etcd requires credentials after the harness seed");
        denied.Error.Should().BeOfType<EtcdHttpException>()
            .Which.IsAuthError.Should().BeTrue();

        var allowed = await fx.Env.Gateway.RangeAsync(fx.Env.Endpoint, "/", ct);
        allowed.IsSuccess.Should().BeTrue(allowed.Error?.Message);
    }
}
