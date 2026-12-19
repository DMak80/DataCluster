using DataCluster.AdminPanel.Api.Configuration;
using Microsoft.Extensions.Configuration;

namespace DataCluster.AdminPanel.UnitTests;

public class AdminPanelEnvironmentSourceTests
{
    [Fact]
    public void Maps_EndpointsArray()
    {
        Environment.SetEnvironmentVariable("ADMINPANEL_ETCD__ENDPOINTS__0", "http://etcd-node-1:2379");
        try
        {
            var config = new ConfigurationBuilder()
                .AddAdminPanelEnvironment()
                .Build();

            config["AdminPanel:Etcd:Endpoints:0"].Should().Be("http://etcd-node-1:2379");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ADMINPANEL_ETCD__ENDPOINTS__0", null);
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
}
