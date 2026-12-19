using System.Security.Cryptography.X509Certificates;
using DataCluster.Shared.Tls;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// mTLS-обработчик исходящих вызовов агентов EtcdNode (arch/adminpanel/01-architecture.md §6):
/// клиентский серт панели из etcd + доверие серверу по client_ca_pem из
/// /workers/api_tls/etcdnode. При смене материала или CA создаётся новый
/// SocketsHttpHandler; старый освобождается после завершения in-flight запросов.
/// HTTP-фоллбека нет.
/// </summary>
public sealed class WorkerTlsHandler(WorkerTlsMaterial material, ISnapshotStore snapshots) : HttpMessageHandler
{
    private sealed class Lease(HttpMessageInvoker invoker, SocketsHttpHandler inner)
    {
        public HttpMessageInvoker Invoker { get; } = invoker;
        public SocketsHttpHandler Inner { get; } = inner;
        public int InFlight;
        public bool Retired;
    }

    private readonly Lock _gate = new();
    private Lease? _lease;
    private (long UpdatedUnix, string? CaPem) _key = (-1, null);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Lease lease;
        lock (_gate)
        {
            lease = EnsureLeaseLocked();
            lease.InFlight += 1;
        }

        try
        {
            return await lease.Invoker.SendAsync(request, ct);
        }
        finally
        {
            lock (_gate)
            {
                lease.InFlight -= 1;
                if (lease.Retired && lease.InFlight == 0)
                    lease.Invoker.Dispose();
            }
        }
    }

    private Lease EnsureLeaseLocked()
    {
        var updated = material.UpdatedUnix;
        var caPem = snapshots.Current?.ServerClientCaPem;
        if (_lease is not null && _key == (updated, caPem))
            return _lease;

        if (_lease is not null)
        {
            _lease.Retired = true;
            if (_lease.InFlight == 0)
                _lease.Invoker.Dispose();
        }

        var handler = BuildHandler(material.ClientCertificate, caPem);
        _lease = new Lease(new HttpMessageInvoker(handler, disposeHandler: true), handler);
        _key = (updated, caPem);
        return _lease;
    }

    internal static SocketsHttpHandler BuildHandler(X509Certificate2? clientCertificate, string? serverCaPem)
    {
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        if (clientCertificate is not null)
            handler.SslOptions.ClientCertificates = new X509CertificateCollection { clientCertificate };

        if (!string.IsNullOrWhiteSpace(serverCaPem))
        {
            try
            {
                var ca = TlsMaterial.LoadPem(serverCaPem);
                handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate is not null && TlsChain.ValidateChain(certificate, ca);
                return handler;
            }
            catch (Exception e) when (e is ArgumentException or System.Security.Cryptography.CryptographicException or FormatException)
            {
                // Битый client_ca_pem — явный отказ, не системное доверие.
            }
        }

        handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => false;

        return handler;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_gate)
            {
                if (_lease is not null)
                {
                    _lease.Retired = true;
                    if (_lease.InFlight == 0)
                        _lease.Invoker.Dispose();
                    _lease = null;
                }
            }
        }

        base.Dispose(disposing);
    }
}
