using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.Shared.Tls;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// mTLS-обработчик исходящих вызовов агентов EtcdNode
/// (arch/adminpanel/01-architecture.md §6): клиентский серт и доверие серверу
/// (client_ca_pem) — из WorkerTlsMaterial (env контейнера), без динамической
/// пересборки. HTTP-фоллбека нет.
/// </summary>
public sealed class WorkerTlsHandler : HttpMessageHandler
{
    private readonly HttpMessageInvoker _invoker;

    public WorkerTlsHandler(WorkerTlsMaterial material)
        => _invoker = new HttpMessageInvoker(
            BuildHandler(material.ClientCertificate, material.ServerCaPem), disposeHandler: true);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => _invoker.SendAsync(request, ct);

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
            catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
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
            _invoker.Dispose();
        base.Dispose(disposing);
    }
}
