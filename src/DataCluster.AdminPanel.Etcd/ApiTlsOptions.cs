using DataCluster.Shared.Core.DI;
using Microsoft.Extensions.Configuration;

namespace DataCluster.AdminPanel.Etcd;

/// <summary>
/// mTLS-материал панели из env контейнера (AdminPanel:Api:Tls):
/// ADMINPANEL_API__TLS__CLIENT_CERT/KEY/CLIENT_CA_PEM.
/// </summary>
[Config("AdminPanel:Api:Tls")]
public sealed class ApiTlsOptions
{
    /// <summary>PEM клиентского серта adminpanel.</summary>
    [ConfigurationKeyName("client_cert")]
    public string? ClientCert { get; set; }

    /// <summary>PEM ключа клиентского серта.</summary>
    [ConfigurationKeyName("client_key")]
    public string? ClientKey { get; set; }

    /// <summary>PEM CA для проверки серверных сертов агентов.</summary>
    [ConfigurationKeyName("client_ca_pem")]
    public string? ClientCaPem { get; set; }
}
