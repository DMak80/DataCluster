using System.Net.Http;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.StartupPanel.Core.Tls;

namespace DataCluster.StartupPanel.Core.Bootstrap;

/// <summary>mTLS-клиент POST /api/etcd/password (arch/startup-panel/03-startup-process.md §3):
/// клиентский серт — бутстрап-клиентский CN seed (временный CA), сервер
/// проверяется только по CA контура и имени host.docker.internal; 200 — Accepted,
/// любой иной код — Rejected, сеть/TLS/таймаут — Unreachable; тело ответа,
/// пароль и PEM не попадают в ошибки и не логируются.</summary>
public sealed class EtcdBootstrapClient : IBootstrapPasswordClient
{
    private const int SuccessCode = 200;
    private readonly HttpClient _http;
    private readonly X509Certificate2? _clientCert;
    private readonly X509Certificate2? _trustedCa;

    public EtcdBootstrapClient(TlsPackage contourTls, BootstrapTlsPackage bootstrap)
    {
        _clientCert = X509Certificate2.CreateFromPem(
            bootstrap.BootstrapClientCertPem, bootstrap.BootstrapClientKeyPem);
        _trustedCa = X509Certificate2.CreateFromPem(contourTls.CaPem);
        var handler = new SocketsHttpHandler();
        handler.SslOptions.ClientCertificates = new X509CertificateCollection { _clientCert };
        handler.SslOptions.RemoteCertificateValidationCallback = ValidateRemote;
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(StartupDefaults.ThresholdsNodeBootSec),
        };
    }

    internal EtcdBootstrapClient(HttpMessageHandler handler)
        => _http = new HttpClient(handler);

    internal X509Certificate2? ClientCertificate => _clientCert;
    internal X509Certificate2? TrustedCa => _trustedCa;

    public async Task<BootstrapPasswordResult> PostPasswordAsync(
        Uri endpoint, string password, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(
                JsonSerializer.Serialize(new { password }), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(endpoint, content, ct);
            var code = (int)response.StatusCode;
            return code == SuccessCode
                ? BootstrapPasswordResult.Success()
                : BootstrapPasswordResult.HttpRejected(code);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return BootstrapPasswordResult.NetworkFailure("timeout");
        }
        catch (Exception e) when (e is HttpRequestException or AuthenticationException or IOException)
        {
            return BootstrapPasswordResult.NetworkFailure(e.Message);
        }
    }

    private bool ValidateRemote(
        object? sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
        => certificate is X509Certificate2 cert && _trustedCa is not null
           && IsServerCertificateAcceptable(cert, _trustedCa, errors);

    internal static bool ValidateServerCertificate(X509Certificate2 certificate, X509Certificate2 trustedCa)
    {
        using var custom = new X509Chain();
        custom.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        custom.ChainPolicy.CustomTrustStore.Add(trustedCa);
        custom.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return custom.Build(certificate);
    }

    internal static bool IsServerCertificateAcceptable(
        X509Certificate2 certificate, X509Certificate2 trustedCa, SslPolicyErrors errors)
        => !errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)
           && ValidateServerCertificate(certificate, trustedCa);

    public void Dispose()
    {
        _http.Dispose();
        _clientCert?.Dispose();
        _trustedCa?.Dispose();
        GC.SuppressFinalize(this);
    }
}
