using System.Net;

namespace DataCluster.AdminPanel.IntegrationTests;

public class HealthzIntegrationTests(EtcdContainerFixture fixture) : IClassFixture<EtcdContainerFixture>
{
    [Fact]
    public async Task Healthz_IsOpen_LivenessFact()
    {
        try
        {
            await using var factory = new PanelFactory(fixture.Endpoint);
            using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
            });

            var response = await client.GetAsync("/api/healthz", TestContext.Current.CancellationToken);

            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .Should().Contain("\"status\":\"ok\"");
        }
        catch
        {
            fixture.MarkFailed();
            throw;
        }
    }
}
