using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Membership;

namespace DataCluster.EtcdNode.UnitTests.Core;

// EtcdNodeNeighborClient (задача 7, 09-api-sections.md §3, g §3): POST
// /api/etcd/password — тело {"password":...}; mTLS (клиентский серт etcdnode +
// доверие CA контура). Код 200 — успех; 4xx/сеть — ошибка С КОДОМ, без тела
// пароля; пароль не логируется / не в сообщении об ошибке.
public class EtcdNodeNeighborClientTests
{
    private const string NodeUrl = "https://etcd-node-00a3-7f3c9a21b4e60d58:8080/api/etcd/password";
    private const string Password = "operator-secret-pw";

    // Запрос: путь /api/etcd/password + тело {"password":...}; 200 — успех.
    [Fact]
    public async Task PostPassword_SendsPasswordBody_AndPath()
    {
        var handler = new CapturingHandler(() => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = new EtcdNodeNeighborClient(handler);

        var result = await client.PostPasswordAsync(
            NodeUrl, Password, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Captured!.RequestUri!.AbsolutePath.Should().Be("/api/etcd/password");
        handler.CapturedBody.Should().Be("""{"password":"operator-secret-pw"}""");
    }

    // Отказ стороны узла (409) — ошибка С КОДОМ, сообщение НЕ содержит пароль.
    [Fact]
    public async Task PostPassword_Rejected_ErrorWithCode_NoPasswordInMessage()
    {
        var handler = new CapturingHandler(() => new HttpResponseMessage(HttpStatusCode.Conflict));
        using var client = new EtcdNodeNeighborClient(handler);

        var result = await client.PostPasswordAsync(
            NodeUrl, Password, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("409");
        result.Error.Message.Should().NotContain(Password, "пароль не попадает в сообщение об ошибке");
    }

    // Сетевая ошибка — ошибка (без пароля в сообщении).
    [Fact]
    public async Task PostPassword_NetworkError_ReturnsError_NoPasswordInMessage()
    {
        var handler = new CapturingHandler(() => throw new HttpRequestException("connection refused"));
        using var client = new EtcdNodeNeighborClient(handler);

        var result = await client.PostPasswordAsync(
            NodeUrl, Password, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain(Password);
    }

    // Боевой конструктор: клиентский серт (CN etcdnode) + CA контура загружены
    // из PEM (конфигурация mTLS).
    [Fact]
    public void Constructor_LoadsClientCertificate_AndTrustedCa()
    {
        var (clientCertPem, clientKeyPem) = GenerateSelfSigned("etcdnode");
        var caPem = GenerateCaPem("contour-ca");
        var material = new ApiTlsMaterial("SERVER-CERT", "SERVER-KEY", caPem, clientCertPem, clientKeyPem);

        using var client = new EtcdNodeNeighborClient(material);

        client.ClientCertificate.Should().NotBeNull("внутренний клиентский серт загружен из PEM");
        client.ClientCertificate!.Subject.Should().Contain("CN=etcdnode");
        client.TrustedCa.Should().NotBeNull("CA контура загружен");
    }

    // Частичный материал (нет клиентского серта) — клиентский серт не загружен,
    // CA загружен (конфигурация не падает).
    [Fact]
    public void Constructor_PartialMaterial_NoClientCert_CaLoaded()
    {
        var caPem = GenerateCaPem("contour-ca");
        var material = new ApiTlsMaterial("SERVER-CERT", "SERVER-KEY", caPem, null, null);

        using var client = new EtcdNodeNeighborClient(material);

        client.ClientCertificate.Should().BeNull("нет ClientCertPem/KeyPem — клиентский серт не загружен");
        client.TrustedCa.Should().NotBeNull();
    }

    private static (string CertPem, string KeyPem) GenerateSelfSigned(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return (cert.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    private static string GenerateCaPem(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        return ca.ExportCertificatePem();
    }

    private sealed class CapturingHandler(Func<HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? Captured { get; private set; }
        public string? CapturedBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            Captured = request;
            CapturedBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(ct);
            return responder();
        }
    }
}
