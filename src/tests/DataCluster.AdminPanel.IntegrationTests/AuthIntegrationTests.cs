using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DataCluster.AdminPanel.IntegrationTests;

public class AuthIntegrationTests(EtcdContainerFixture fixture) : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task Login_ByPassword_CookieSession_AndRateLimit()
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

            var wrong = await client.PostAsJsonAsync("/api/auth/login", new { password = "bad" }, TestContext.Current.CancellationToken);
            wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var ok = await client.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, TestContext.Current.CancellationToken);
            ok.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var me = await client.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);
            me.StatusCode.Should().Be(HttpStatusCode.OK);
            using var meJson = JsonDocument.Parse(await me.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            meJson.RootElement.GetProperty("authenticated").GetBoolean().Should().BeTrue();

            await using var limitedFactory = new PanelFactory(agent.Url, fixture);
            await limitedFactory.EnsureRefreshedAsync(TestContext.Current.CancellationToken);
            using var limited = limitedFactory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
            });
            for (var attempt = 0; attempt < 5; attempt++)
                await limited.PostAsJsonAsync("/api/auth/login", new { password = "bad" }, TestContext.Current.CancellationToken);
            var sixth = await limited.PostAsJsonAsync("/api/auth/login", new { password = fixture.Password }, TestContext.Current.CancellationToken);

            sixth.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            sixth.Headers.RetryAfter.Should().NotBeNull();
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
