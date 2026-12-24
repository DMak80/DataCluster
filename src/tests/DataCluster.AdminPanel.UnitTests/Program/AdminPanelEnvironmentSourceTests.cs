using DataCluster.AdminPanel.Api.Configuration;
using Microsoft.Extensions.Configuration;

namespace DataCluster.AdminPanel.UnitTests;

[CollectionDefinition("AdminPanelEnvironment", DisableParallelization = true)]
public sealed class AdminPanelEnvironmentCollection;

[Collection("AdminPanelEnvironment")]
public class AdminPanelEnvironmentSourceTests
{
    [Fact]
    public void Maps_AuthPasswordHashAndPanelTls()
    {
        Environment.SetEnvironmentVariable("ADMINPANEL_AUTH__PASSWORD_HASH", "$sha256$x");
        Environment.SetEnvironmentVariable("ADMINPANEL_TLS__CERT", "CERT");
        Environment.SetEnvironmentVariable("ADMINPANEL_TLS__KEY", "KEY");
        try
        {
            var config = new ConfigurationBuilder()
                .AddAdminPanelEnvironment()
                .Build();

            config["AdminPanel:auth:password_hash"].Should().Be("$sha256$x");
            config["AdminPanel:tls:cert"].Should().Be("CERT");
            config["AdminPanel:tls:key"].Should().Be("KEY");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ADMINPANEL_AUTH__PASSWORD_HASH", null);
            Environment.SetEnvironmentVariable("ADMINPANEL_TLS__CERT", null);
            Environment.SetEnvironmentVariable("ADMINPANEL_TLS__KEY", null);
        }
    }

    [Fact]
    public void MapsNestedName()
    {
        Environment.SetEnvironmentVariable("ADMINPANEL_WORKERS__TIMEOUTSEC", "5");
        try
        {
            var config = new ConfigurationBuilder()
                .AddAdminPanelEnvironment()
                .Build();

            config["AdminPanel:Workers:TimeoutSec"].Should().Be("5");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ADMINPANEL_WORKERS__TIMEOUTSEC", null);
        }
    }

    [Fact]
    public void Maps_ApiEndpointsArray()
    {
        Environment.SetEnvironmentVariable("ADMINPANEL_API__ENDPOINTS__0", "https://etcd-node-1:8080");
        try
        {
            var config = new ConfigurationBuilder().AddAdminPanelEnvironment().Build();
            config["AdminPanel:Api:Endpoints:0"].Should().Be("https://etcd-node-1:8080");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ADMINPANEL_API__ENDPOINTS__0", null);
        }
    }
}
