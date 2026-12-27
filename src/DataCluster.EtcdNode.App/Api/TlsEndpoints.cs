using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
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
        bool tempCertGateActive = false;
        switch (managedCert?.Status)
        {
            // Для managed фоллбэка на общий серт /workers/api_tls/etcdnode нет:
            // до чтения постоянного серта из etcd грани работает на временном
            // env-серте только для POST /api/etcd/password (07-api.md §1, §3).
            case var status when role == EtcdNodeRole.Managed && status != ManagedCertStatus.Found:
                serverCert = LoadServerCertificate(tls);
                source = "env";
                tempCertGateActive = true;
                break;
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
        // Для managed: временный env-серт (только пароль, 403-гейт) либо
        // постоянный серт узла из etcd (без фоллбэка на общий серт).
        // Клиентский CA mTLS: client_ca_pem ключа /workers/api_tls/etcdnode
        // (arch/etcdnode/07-api.md §3); для managed — публичный CA общего ключа
        // из managedCert.ClientCaPem, во временной фазе — env-фоллбек
        // ETCDNODE_API_TLS_CLIENT_CA; поля нет — fail-fast.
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

        // Серверный серт выбирается на каждом новом соединении (07-api.md §3):
        // подстановка постоянного серта из etcd вместо временного env-серта
        // без перезапуска сервера и агента, одновременно снятие 403-гейта.
        var certSlot = new ActiveServerCertSlot(serverCert, source, tempCertGateActive);
        builder.Services.AddSingleton(certSlot);
        if (tempCertGateActive)
            builder.Services.AddSingleton<IStartupFilter>(new TempCertGateStartupFilter(certSlot));

        var httpsOptions = new HttpsConnectionAdapterOptions
        {
            ServerCertificate = serverCert,
            ServerCertificateSelector = (_, _) => certSlot.Current,
            ClientCertificateMode = ClientCertificateMode.AllowCertificate,
        };
        httpsOptions.AllowAnyClientCertificate();
        builder.WebHost.ConfigureKestrel(o => o.ListenAnyIP(port, lo => lo.UseHttps(httpsOptions)));
        return new ApiTlsSetup(serverCert, source, warning, clientCa) { CertSlot = certSlot };
    }
    /// <summary>ClientCa — CA контура (client_ca_pem), по которому слот доверия
    /// проверяет клиентские серты ПОСЛЕ бутстрапа; используется Program.cs для
    /// onTrustSwitch → ApiTrustSlot.SwapToContourCa (задача 6). В WAF-режиме — null.</summary>
    public sealed record ApiTlsSetup(
        X509Certificate2? ServerCert, string? Source, string? Warning,
        X509Certificate2? ClientCa = null)
    {
        internal ActiveServerCertSlot? CertSlot { get; init; }

        /// <summary>Серт, подставляемый для новых соединений (для Managed меняется
        /// после чтения постоянного серта из etcd).</summary>
        public X509Certificate2? ActiveServerCert => CertSlot?.Current ?? ServerCert;

        /// <summary>Источник сейчас подставляемого серта.</summary>
        public string? ActiveCertSource => CertSlot?.Source ?? Source;

        /// <summary>Активен 403-гейт временного env-серта (только Managed до
        /// подстановки постоянного серта из etcd).</summary>
        public bool TempCertGateActive => CertSlot?.TempCertGateActive ?? false;

        /// <summary>Контракт для задачи 16 (Program.cs): подстановка постоянного
        /// серта managed-узла из etcd для новых соединений и снятие 403-гейта.
        /// Env-серт забывается (слот перестаёт его возвращать).</summary>
        public void ActivateNodeCertificate(ManagedCertRead managedCert)
        {
            if (CertSlot is null)
                throw new InvalidOperationException(
                    "EtcdNode:Api:Tls: ActivateNodeCertificate is available for Managed role only");
            CertSlot.ActivateNodeCertificate(managedCert);
        }
    }

    /// <summary>Слот текущего сервера Kestrel и гейта временного env-серта.
    /// Запись — только ActivateNodeCertificate после чтения постоянного серта
    /// из локального etcd; чтение — ServerCertificateSelector и middleware на
    /// каждом соединении/запросе.</summary>
    internal sealed class ActiveServerCertSlot
    {
        private readonly object _sync = new();
        private X509Certificate2 _current;
        private string _source;
        private bool _tempCertGateActive;

        public ActiveServerCertSlot(X509Certificate2 current, string? source, bool tempCertGateActive)
        {
            _current = current;
            _source = source ?? "env";
            _tempCertGateActive = tempCertGateActive;
        }

        public X509Certificate2 Current { get { lock (_sync) return _current; } }
        public string Source { get { lock (_sync) return _source; } }
        public bool TempCertGateActive { get { lock (_sync) return _tempCertGateActive; } }

        public void ActivateNodeCertificate(ManagedCertRead managedCert)
        {
            if (managedCert.Status != ManagedCertStatus.Found
                || managedCert.CertPem is null || managedCert.KeyPem is null)
                throw new ApplicationException(
                    "EtcdNode:Api:Tls: node server certificate is not Found — cannot substitute the env certificate");
            var cert = TlsMaterial.LoadPemPair(managedCert.CertPem, managedCert.KeyPem);
            var source = "etcd:" + (managedCert.Key ?? "/workers/api_tls/servers/etcdnode/<name>");
            lock (_sync)
            {
                _current = cert;
                _source = source;
                _tempCertGateActive = false;
            }
        }
    }

    /// <summary>Вставка 403-гейта временного env-серта до EtcdNodeApiAuthMiddleware
    /// без правки Program.cs (07-api.md §1): пока подставляется временный серт,
    /// все запросы по клиентскому сертификату кроме POST /api/etcd/password → 403;
    /// открытые грани без серта не подчиняются ограничению.</summary>
    internal sealed class TempCertGateStartupFilter(ActiveServerCertSlot slot) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.UseMiddleware<TempCertGateMiddleware>(slot);
                next(app);
            };
    }

    internal sealed class TempCertGateMiddleware(RequestDelegate next, ActiveServerCertSlot slot)
    {
        public async Task InvokeAsync(HttpContext context)
        {
            if (!slot.TempCertGateActive)
            {
                await next(context);
                return;
            }

            var path = context.Request.Path.Value ?? "/";
            // Открытые грани без клиентского серта (07-api.md §1): /healthz,
            // /metrics и GET /api/discovery/nodes — ограничению не подчиняются.
            if (!IsApiPath(path)
                || (HttpMethods.IsGet(context.Request.Method) && IsDiscoveryNodes(path)))
            {
                await next(context);
                return;
            }

            // Закрытые /api/* без клиентского серта — 401 по общей политике
            // (07-api.md §1, 09-api-sections.md §6): отдаётся
            // EtcdNodeApiAuthMiddleware, 403-гейт его не перехватывает.
            if (context.Connection.ClientCertificate is null)
            {
                await next(context);
                return;
            }

            // Запросы С клиентским сертом, кроме POST /api/etcd/password → 403
            // (07-api.md §1, ответ пользователя №6).
            if (HttpMethods.IsPost(context.Request.Method)
                && path.Equals("/api/etcd/password", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        }

        private static bool IsApiPath(string path)
            => path.Equals("/api", StringComparison.OrdinalIgnoreCase)
               || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);

        private static bool IsDiscoveryNodes(string path)
            => path.Equals("/api/discovery/nodes", StringComparison.OrdinalIgnoreCase)
               || path.Equals("/api/discovery/nodes/", StringComparison.OrdinalIgnoreCase);
    }

    private static X509Certificate2? LoadServerCertificate(TlsOptions tls)
    {
        var certPem = tls.ServerCertPem ?? TlsMaterial.ReadPemFile(tls.ServerCertPath);
        var keyPem = tls.ServerKeyPem ?? TlsMaterial.ReadPemFile(tls.ServerKeyPath);
        if (certPem is null || keyPem is null) return null;
        return TlsMaterial.LoadPemPair(certPem, keyPem);
    }

}
