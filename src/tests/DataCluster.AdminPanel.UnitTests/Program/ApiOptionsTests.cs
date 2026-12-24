using DataCluster.AdminPanel.Api.Auth;
using DataCluster.AdminPanel.Api.Configuration;
using DataCluster.AdminPanel.Api.Https;
using DataCluster.AdminPanel.Etcd;
using Microsoft.Extensions.Configuration;

namespace DataCluster.AdminPanel.UnitTests;

[Collection("AdminPanelEnvironment")]
public class ApiOptionsTests
{
    [Fact]
    public void ApiAndTls_BindFromAdminPanelEnvironment()
    {
        var names = new[]
        {
            "ADMINPANEL_API__ENDPOINTS__0",
            "ADMINPANEL_API__ENDPOINTS__1",
            "ADMINPANEL_API__TLS__CLIENT_CERT",
            "ADMINPANEL_API__TLS__CLIENT_KEY",
            "ADMINPANEL_API__TLS__CLIENT_CA_PEM",
        };
        var values = new[]
        {
            "https://etcd-node-1:8080",
            "https://etcd-seed:8080",
            "CERT-PEM",
            "KEY-PEM",
            "CA-PEM",
        };
        for (var i = 0; i < names.Length; i++)
            Environment.SetEnvironmentVariable(names[i], values[i]);
        try
        {
            var config = new ConfigurationBuilder().AddAdminPanelEnvironment().Build();
            var api = config.GetSection("AdminPanel:Api").Get<ApiOptions>();
            var tls = config.GetSection("AdminPanel:Api:Tls").Get<ApiTlsOptions>();

            api!.Endpoints.Should().Equal("https://etcd-node-1:8080", "https://etcd-seed:8080");
            tls!.ClientCert.Should().Be("CERT-PEM");
            tls.ClientKey.Should().Be("KEY-PEM");
            tls.ClientCaPem.Should().Be("CA-PEM");
        }
        finally
        {
            foreach (var name in names)
                Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void AuthPasswordHashAndPanelTls_BindFromAdminPanelEnvironment()
    {
        var names = new[]
        {
            "ADMINPANEL_AUTH__PASSWORD_HASH",
            "ADMINPANEL_TLS__CERT",
            "ADMINPANEL_TLS__KEY",
        };
        var values = new[] { "$sha256$x", "CERT", "KEY" };
        for (var i = 0; i < names.Length; i++)
            Environment.SetEnvironmentVariable(names[i], values[i]);
        try
        {
            var config = new ConfigurationBuilder().AddAdminPanelEnvironment().Build();
            var auth = config.GetSection("AdminPanel:Auth").Get<AuthOptions>();
            var tls = config.GetSection("AdminPanel:Tls").Get<PanelTlsOptions>();

            auth!.PasswordHash.Should().Be("$sha256$x");
            tls!.Cert.Should().Be("CERT");
            tls.Key.Should().Be("KEY");
        }
        finally
        {
            foreach (var name in names)
                Environment.SetEnvironmentVariable(name, null);
        }
    }
}
