using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using DataCluster.AdminPanel.Api.Https;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.AdminPanel.IntegrationTests;

public class HttpsIntegrationTests
{
    [Fact]
    public async Task RealKestrel_ListensOnlyHttps_OnDynamicPort()
    {
        var (certPem, keyPem) = TestPki.SelfSignedPanel("panel");
        var store = new PanelTlsStore();
        store.Publish(TestPki.LoadPair(certPem, keyPem), "test");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(https =>
                https.ServerCertificateSelector = (_, _) => store.ActiveCertificate)));
        var app = builder.Build();
        app.MapGet("/api/healthz", () => Results.Ok(new { status = "ok" }));

        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var httpsUrl = address.Replace("0.0.0.0", "127.0.0.1");
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
            };
            using var client = new HttpClient(handler);

            var response = await client.GetAsync(httpsUrl + "/api/healthz", TestContext.Current.CancellationToken);
            response.StatusCode.Should().Be(HttpStatusCode.OK);

            var port = new Uri(httpsUrl).Port;
            using var plain = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var plainRequest = () => plain.GetAsync($"http://127.0.0.1:{port}/api/healthz", TestContext.Current.CancellationToken);
            await plainRequest.Should().ThrowAsync<HttpRequestException>();
        }
        finally
        {
            await app.StopAsync(TimeSpan.FromSeconds(5));
            await app.DisposeAsync();
        }
    }
}
