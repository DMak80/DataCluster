namespace DataCluster.AdminPanel.IntegrationTests;

// Харнесс в роли seed (спека §6.1): etcd поднят с аутентификацией;
// анонимный запрос отклоняется, credentialed-шлюз читает ключи.
public sealed class SeedHarnessIntegrationTests(EtcdContainerFixture fixture)
    : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task HarnessSeed_EnablesAuth_AnonymousRejected_CredentialsAccepted()
    {
        try
        {
            var ct = TestContext.Current.CancellationToken;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var anonymous = new EtcdGateway(http);
            var denied = await anonymous.RangeAsync(fixture.Endpoint, "/etcd/config", ct);
            denied.IsSuccess.Should().BeFalse("etcd requires credentials after the harness seed");
            denied.Error.Should().BeOfType<EtcdHttpException>()
                .Which.IsAuthError.Should().BeTrue();

            var allowed = await fixture.NewGateway().RangeAsync(fixture.Endpoint, "/etcd/config", ct);
            allowed.IsSuccess.Should().BeTrue(allowed.Error?.Message);
            allowed.Value.Should().Contain(kv => kv.Key == "/etcd/config");
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
