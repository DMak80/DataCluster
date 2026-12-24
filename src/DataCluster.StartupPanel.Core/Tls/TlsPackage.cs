namespace DataCluster.StartupPanel.Core.Tls;

/// <summary>Per-install TLS-пакет контура (arch/startup-panel/04-tls-zip.md §1):
/// PEM-строки в памяти панели; приватные ключи в логи не пишутся. CaKeyPem,
/// PanelCertPem и PanelKeyPem обязательны для runtime-пакета; панельный серт
/// заполняется на шаге tls-settings и в ZIP не входит.
/// InternalClientCertPem/InternalClientKeyPem — runtime-клиент CN `etcdnode`
/// из CA контура, только память, в ZIP не входит.</summary>
public sealed record TlsPackage(
    string CaPem,
    string ServerCertPem,
    string ServerKeyPem,
    string ClientCertPem,
    string ClientKeyPem,
    string? CaKeyPem = null,
    string? PanelCertPem = null,
    string? PanelKeyPem = null,
    string? InternalClientCertPem = null,
    string? InternalClientKeyPem = null);
