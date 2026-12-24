using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Tls;

namespace DataCluster.AdminPanel.Api.Certs;

/// <summary>
/// Read-only проверка сертов mTLS-грани (arch/adminpanel/03-panels.md §3):
/// серверный /workers/api_tls/etcdnode и все сервисы api-client=true.
/// Источник публичных сертов — только EtcdSnapshot.WorkerCerts; собственный
/// клиентский серт/ключ и CA проверки — из env (WorkerTlsMaterial).
/// </summary>
public sealed class CertificateCheckService(
    ISnapshotStore store,
    WorkerTlsMaterial material,
    TimeProvider time)
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    public IReadOnlyList<CertCheck> Check()
    {
        var snapshot = store.Current;
        var caPem = material.ServerCaPem;
        var hasClientCertificate = material.ClientCertificate is not null;
        var checks = new List<CertCheck>
        {
            CheckOne("etcdnode", Find(snapshot, "etcdnode"), caPem,
                isServer: true, isOwn: false, hasClientCertificate),
        };
        foreach (var name in snapshot?.ApiClientServices ?? [])
        {
            checks.Add(CheckOne(name, Find(snapshot, name), caPem,
                isServer: false, isOwn: name == "adminpanel", hasClientCertificate));
        }

        return checks;
    }

    private static WorkerCertEntry? Find(EtcdSnapshot? snapshot, string name)
        => snapshot?.WorkerCerts.FirstOrDefault(e => e.Name == name);

    private CertCheck CheckOne(
        string name,
        WorkerCertEntry? entry,
        string? caPem,
        bool isServer,
        bool isOwn,
        bool hasClientCertificate)
    {
        if (entry is null)
            return new CertCheck(name, false, "certificate missing in etcd", isServer, isOwn);

        if (isOwn && !hasClientCertificate)
            return new CertCheck(name, false, "own client certificate is missing in env", isServer, isOwn);

        var now = time.GetUtcNow();
        if (now < entry.Cert.NotBefore || now > entry.Cert.NotAfter)
            return new CertCheck(name, false, "certificate is expired or not yet valid", isServer, isOwn);

        if (entry.RawData is null)
            return new CertCheck(name, false, "certificate bytes are unavailable", isServer, isOwn);

        using var certificate = X509CertificateLoader.LoadCertificate(entry.RawData);
        var requiredOid = isServer ? ServerAuthOid : ClientAuthOid;
        var eku = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        if (eku is null || !eku.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == requiredOid))
            return new CertCheck(name, false,
                isServer ? "EKU serverAuth is missing" : "EKU clientAuth is missing", isServer, isOwn);

        if (string.IsNullOrWhiteSpace(caPem))
            return new CertCheck(name, false, "client CA is missing", isServer, isOwn);

        try
        {
            var ca = TlsMaterial.LoadPem(caPem);
            if (!TlsChain.ValidateChain(certificate, ca))
                return new CertCheck(name, false, "certificate chain does not match client CA", isServer, isOwn);
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
        {
            return new CertCheck(name, false, $"client CA is broken: {e.Message}", isServer, isOwn);
        }

        return new CertCheck(name, true, null, isServer, isOwn);
    }
}
