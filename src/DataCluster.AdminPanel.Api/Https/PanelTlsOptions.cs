using DataCluster.Shared.Core.DI;

namespace DataCluster.AdminPanel.Api.Https;

/// <summary>Серт и ключ HTTPS панели из env контейнера (AdminPanel:Tls):
/// ADMINPANEL_TLS__CERT/KEY; читаются один раз при старте.</summary>
[Config("AdminPanel:Tls")]
public sealed class PanelTlsOptions
{
    public string? Cert { get; set; }
    public string? Key { get; set; }
}
