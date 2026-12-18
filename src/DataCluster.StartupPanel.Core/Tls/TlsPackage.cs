namespace DataCluster.StartupPanel.Core.Tls;

/// <summary>Per-install TLS-пакет контура (arch/startup-panel/04-tls-zip.md §1):
/// PEM-строки в памяти панели; приватные ключи в логи не пишутся.</summary>
public sealed record TlsPackage(
    string CaPem,
    string ServerCertPem,
    string ServerKeyPem,
    string ClientCertPem,
    string ClientKeyPem);
