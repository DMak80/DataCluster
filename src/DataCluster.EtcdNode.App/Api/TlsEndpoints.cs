using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using DataCluster.Shared.Tls;

namespace DataCluster.EtcdNode.App.Api;

public static class TlsEndpoints
{
    public static ApiTlsSetup ConfigureMtls(
        WebApplicationBuilder builder, TlsOptions tls, int port, ManagedCertRead? managedCert = null)
    {
        if (tls.AllowInsecureHttp)
        {
            builder.Services.AddSingleton(new ClientCertAuthOptions(Enabled: false, ClientCa: null));
            return new ApiTlsSetup(null, null, null); // WAF-тесты; warning логирует Program
        }
        X509Certificate2? serverCert;
        string? source;
        string? warning = null;
        switch (managedCert?.Status)
        {
            case ManagedCertStatus.Found:
                serverCert = TlsMaterial.LoadPemPair(managedCert.CertPem!, managedCert.KeyPem!);
                source = "etcd:/workers/api_tls/etcdnode";
                break;
            case ManagedCertStatus.Broken:
                throw new ApplicationException(
                    $"EtcdNode:Api:Tls: key /workers/api_tls/etcdnode is broken ({managedCert.Error}) — "
                    + "the leader EtcdNode reissues it on the next tick");
            default:
                serverCert = LoadServerCertificate(tls);
                source = "env";
                if (managedCert?.Status == ManagedCertStatus.Unreachable)
                    warning = $"etcd unreachable ({managedCert.Error}) — starting on the env certificate";
                break;
        }
        if (serverCert is null)
            throw new ApplicationException(
                "EtcdNode:Api:Tls: server certificate/key not set (ETCDNODE_API_TLS_CERT/KEY or *_PATH; etcd key /workers/api_tls/etcdnode)");
        // Отсутствующий managed-ключ — штатный env-фоллбек; битый ключ —
        // fail-fast: лидер перевыпустит его на следующем тике.
        // Клиентский CA mTLS: client_ca_pem ключа /workers/api_tls/etcdnode
        // (arch/etcdnode/07-api.md §3); поля нет (старый ключ) — env-фоллбек.
        var clientCaPem = managedCert?.Status == ManagedCertStatus.Found
                          && !string.IsNullOrWhiteSpace(managedCert.ClientCaPem)
            ? managedCert.ClientCaPem
            : tls.ClientCaPem ?? TlsMaterial.ReadPemFile(tls.ClientCaPath);
        var clientCa = clientCaPem is { } ca ? TlsMaterial.LoadPem(ca) : null;
        if (clientCa is null)
            throw new ApplicationException(
                "EtcdNode:Api:Tls: ClientCA not set (client_ca_pem of /workers/api_tls/etcdnode or ETCDNODE_API_TLS_CLIENT_CA[_PATH])");
        builder.Services.AddSingleton(new ClientCertAuthOptions(Enabled: true, ClientCa: clientCa));
        var httpsOptions = new HttpsConnectionAdapterOptions
        {
            ServerCertificate = serverCert,
            ClientCertificateMode = ClientCertificateMode.AllowCertificate,
        };
        httpsOptions.AllowAnyClientCertificate();
        builder.WebHost.ConfigureKestrel(o => o.ListenAnyIP(port, lo => lo.UseHttps(httpsOptions)));
        return new ApiTlsSetup(serverCert, source, warning);
    }
    public sealed record ApiTlsSetup(X509Certificate2? ServerCert, string? Source, string? Warning);
    private static X509Certificate2? LoadServerCertificate(TlsOptions tls)
    {
        var certPem = tls.ServerCertPem ?? TlsMaterial.ReadPemFile(tls.ServerCertPath);
        var keyPem = tls.ServerKeyPem ?? TlsMaterial.ReadPemFile(tls.ServerKeyPath);
        if (certPem is null || keyPem is null) return null;
        return TlsMaterial.LoadPemPair(certPem, keyPem);
    }

}
