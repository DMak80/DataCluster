using System.Net;
using System.Net.Http.Json;

namespace DataCluster.AdminPanel.IntegrationTests;

public class ApiGuardIntegrationTests(EtcdContainerFixture fixture) : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task DefaultDeny_UnknownApi_AndHealthz()
    {
        try
        {
            await using var agent = await FakeEtcdNodeAgent.StartAsync(
                fixture.ServerCertPem, fixture.ServerKeyPem, fixture.CaPem, new FakeAdminPanelBackend(fixture.Keys));
            await using var factory = new PanelFactory(agent.Url, fixture);
            await factory.EnsureRefreshedAsync(TestContext.Current.CancellationToken);
            using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
            });

            (await client.GetAsync("/api/healthz", TestContext.Current.CancellationToken)).StatusCode
                .Should().Be(HttpStatusCode.OK);
            (await client.GetAsync("/api/overview", TestContext.Current.CancellationToken)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync("/api/foo", TestContext.Current.CancellationToken)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized);

            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, TestContext.Current.CancellationToken);
            login.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var unknown = await client.GetAsync("/api/foo", TestContext.Current.CancellationToken);
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
            unknown.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
