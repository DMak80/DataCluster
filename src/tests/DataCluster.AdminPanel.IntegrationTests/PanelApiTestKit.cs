using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.IntegrationTests;

internal static class PanelApiTestKit
{
    public static ServiceProvider Provider(string certPem, string keyPem, string caPem)
    {
        var material = new WorkerTlsMaterial(
            Options.Create(new ApiTlsOptions { ClientCert = certPem, ClientKey = keyPem, ClientCaPem = caPem }),
            NullLogger<WorkerTlsMaterial>.Instance);
        var services = new ServiceCollection();
        services.AddHttpClient(WorkerApiGateway.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new WorkerTlsHandler(material));
        return services.BuildServiceProvider();
    }

    public static WorkerApiGateway Gateway(IDiscoveryStore discovery, ServiceProvider provider)
        => new(Options.Create(new WorkerApiOptions()),
            provider.GetRequiredService<IHttpClientFactory>(), discovery);
}
