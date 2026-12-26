using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using DataCluster.Shared.Tls;

namespace DataCluster.EtcdNode.App.Api;

public static class TlsEndpoints
{
    public static ApiTlsSetup ConfigureMtls(
        WebApplicationBuilder builder, TlsOptions tls, int port, ManagedCertRead? managedCert = null,
        EtcdNodeRole role = EtcdNodeRole.Seed)
    {
        if (tls.AllowInsecureHttp)
        {
            builder.Services.AddSingleton(new ClientCertAuthOptions(Enabled: false, ClientCa: null));
            // WAF-режим: EtcdNodeApiAuthMiddleware pass-through (CurrentCa не нужен).
            builder.Services.AddSingleton(new EtcdNodeApiAuthOptions(
                Enabled: false, Trust: new ApiTrustSlot(null, bootstrapActive: false)));
            return new ApiTlsSetup(null, null, null); // WAF-тесты; warning логирует Program
        }
        X509Certificate2? serverCert;
        string? source;
        string? warning = null;
        switch (managedCert?.Status)
        {
            // Managed-узел не имеет фоллбэка на общий/env-серт: при отсутствии
            // или невалидности ключа узла старт прерывается (arch/etcdnode/07-api.md §3).
            case var status when role == EtcdNodeRole.Managed && status != ManagedCertStatus.Found:
                var keyHint = managedCert?.Key is { Length: > 0 } key ? $" (key: {key})" : "";
                throw new ApplicationException(
                    $"EtcdNode:Api:Tls: managed node server certificate is {status?.ToString() ?? "null"} ({managedCert?.Error}) — "
                    + "fail-fast without fallback to the shared certificate" + keyHint);
            case ManagedCertStatus.Found:
                serverCert = TlsMaterial.LoadPemPair(managedCert.CertPem!, managedCert.KeyPem!);
                source = role == EtcdNodeRole.Managed
                    ? "etcd:" + (managedCert.Key ?? "/workers/api_tls/servers/etcdnode/<name>")
                    : "etcd:/workers/api_tls/etcdnode";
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
        // Для seed/external: отсутствующий managed-ключ — штатный env-фоллбек;
        // битый ключ — fail-fast (лидер перевыпустит его на следующем тике).
        // Для managed fail-fast без фоллбэка выполняется в switch выше.
        // Клиентский CA mTLS: client_ca_pem ключа /workers/api_tls/etcdnode
        // (arch/etcdnode/07-api.md §3); для managed — публичный CA общего ключа
        // из managedCert.ClientCaPem; поля нет (старый ключ) — env-фоллбек.
        var clientCaPem = managedCert?.Status == ManagedCertStatus.Found
                          && !string.IsNullOrWhiteSpace(managedCert.ClientCaPem)
            ? managedCert.ClientCaPem
            : tls.ClientCaPem ?? TlsMaterial.ReadPemFile(tls.ClientCaPath);
        var clientCa = clientCaPem is { } ca ? TlsMaterial.LoadPem(ca) : null;
        if (clientCa is null)
            throw new ApplicationException(
                "EtcdNode:Api:Tls: ClientCA not set (client_ca_pem of /workers/api_tls/etcdnode or ETCDNODE_API_TLS_CLIENT_CA[_PATH])");
        builder.Services.AddSingleton(new ClientCertAuthOptions(Enabled: true, ClientCa: clientCa));

        // Слот доверия API-грани (09-api-sections.md §4): seed с BootstrapCaPem —
        // временный CA (BootstrapActive=true; серты панели CN seed проверяются по
        // нему до включения auth); иначе — CA контура. BootstrapCaPem задаётся
        // только seed (09 §4 «только seed»); переключение на CA контура —
        // EtcdAuthProcess: после бутстрапа BOOTSTRAP_WRITE → SwapToContourCa
        // либо при обнаружении уже включённого auth у seed (`AUTH_PROBE` →
        // `ETCD_AUTH_ENABLED`, g §2) (задача 6).
        X509Certificate2? bootstrapCa = tls.BootstrapCaPem is { Length: > 0 } bootstrapPem
            ? TlsMaterial.LoadPem(bootstrapPem)
            : null;
        var trustSlot = new ApiTrustSlot(bootstrapCa ?? clientCa, bootstrapActive: bootstrapCa is not null);
        builder.Services.AddSingleton(trustSlot);
        builder.Services.AddSingleton(new EtcdNodeApiAuthOptions(Enabled: true, Trust: trustSlot));

        var httpsOptions = new HttpsConnectionAdapterOptions
        {
            ServerCertificate = serverCert,
            ClientCertificateMode = ClientCertificateMode.AllowCertificate,
        };
        httpsOptions.AllowAnyClientCertificate();
        builder.WebHost.ConfigureKestrel(o => o.ListenAnyIP(port, lo => lo.UseHttps(httpsOptions)));
        return new ApiTlsSetup(serverCert, source, warning, clientCa);
    }
    /// <summary>ClientCa — CA контура (client_ca_pem), по которому слот доверия
    /// проверяет клиентские серты ПОСЛЕ бутстрапа; используется Program.cs для
    /// onTrustSwitch → ApiTrustSlot.SwapToContourCa (задача 6). В WAF-режиме — null.</summary>
    public sealed record ApiTlsSetup(
        X509Certificate2? ServerCert, string? Source, string? Warning,
        X509Certificate2? ClientCa = null);
    private static X509Certificate2? LoadServerCertificate(TlsOptions tls)
    {
        var certPem = tls.ServerCertPem ?? TlsMaterial.ReadPemFile(tls.ServerCertPath);
        var keyPem = tls.ServerKeyPem ?? TlsMaterial.ReadPemFile(tls.ServerKeyPath);
        if (certPem is null || keyPem is null) return null;
        return TlsMaterial.LoadPemPair(certPem, keyPem);
    }

}
