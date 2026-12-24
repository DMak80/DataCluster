namespace DataCluster.StartupPanel.Core.Tls;

/// <summary>Временный бутстрап-материал прогона (arch/startup-panel/04-tls-zip.md §1):
/// CA `datacluster-bootstrap-ca` (CN, RSA 4096, 1 день) и подписанный им
/// клиентский серт панели CN `seed`, EKU clientAuth, RSA 2048, 1 день.
/// Только в памяти прогона; в ZIP не входит; приватные ключи не логируются.</summary>
public sealed record BootstrapTlsPackage(
    string BootstrapCaCertPem,
    string BootstrapCaKeyPem,
    string BootstrapClientCertPem,
    string BootstrapClientKeyPem);
