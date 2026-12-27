using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core;

namespace DataCluster.EtcdNode.Core.Api;

/// <summary>Клиент исходящих вызовов API соседнего узла
/// <c>POST /api/etcd/password</c> (задачи 7/8; arch/etcdnode/09-api-sections.md §3,
/// processes/g-etcd-auth.md §3): лидер выдаёт пароль членам managed/external при
/// создании/доводке узла. mTLS: клиентский серт — внутренний <c>etcdnode</c>
/// (ClientCertPem/KeyPem), доверие — CA контура (ClientCaPem); серверный серт
/// SAN-канонический (00-etcd-contract.md §1 «Параметры выпуска сертов API»).
/// Пароль НЕ логируется и не включается в сообщения об ошибках — только HTTP-код
/// или сетевая ошибка. Код 200 — успех; 4xx/5xx/сеть — <see cref="Result.Failed"/>.</summary>
public sealed class EtcdNodeNeighborClient : IDisposable
{
    private const int SuccessCode = 200;

    private readonly HttpClient _http;
    private readonly HttpClient _healthHttp;
    private readonly SocketsHttpHandler? _healthHandler;
    private readonly X509Certificate2? _clientCert;
    private readonly X509Certificate2? _caCert;

    /// <summary>Боевой конструктор: SocketsHttpHandler с клиентским сертом
    /// (ClientCertPem/KeyPem — внутренний etcdnode) и доверием к CA контура
    /// (ClientCaPem). Сертификаты живут вместе с клиентом (освобождение —
    /// <see cref="Dispose"/>).</summary>
    public EtcdNodeNeighborClient(ApiTlsMaterial tlsMaterial)
    {
        var handler = new SocketsHttpHandler();
        _clientCert = CreatePemCert(tlsMaterial.ClientCertPem, tlsMaterial.ClientKeyPem);
        if (_clientCert is not null)
            handler.SslOptions.ClientCertificates = new X509CertificateCollection { _clientCert };
        _caCert = CreatePemCert(tlsMaterial.ClientCaPem, keyPem: null);
        if (_caCert is not null)
            handler.SslOptions.RemoteCertificateValidationCallback = ValidateServerCertificate;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };

        // Открытая грань /healthz: отдельный handler БЕЗ ClientCertificates
        // (07-api.md §1, §2; spec.md §4.2 условие 2).
        _healthHandler = new SocketsHttpHandler();
        _healthHttp = new HttpClient(_healthHandler) { Timeout = TimeSpan.FromSeconds(10) };
    }

    /// <summary>Конструктор для юнит-тестов (fake handler перехватывает запрос;
    /// TLS-слой не исполняется).</summary>
    internal EtcdNodeNeighborClient(HttpMessageHandler handler)
    {
        _http = new HttpClient(handler);
        _healthHttp = new HttpClient(handler, disposeHandler: false);
    }

    /// <summary>Клиентский серт (внутренний etcdnode) — для юнит-проверки
    /// конфигурации mTLS (боевой конструктор).</summary>
    internal X509Certificate2? ClientCertificate => _clientCert;

    /// <summary>Клиентские серты открытой грани /healthz — для юнит-проверки
    /// отсутствия клиентского серта (боевой конструктор).</summary>
    internal X509CertificateCollection? HealthClientCertificates
        => _healthHandler?.SslOptions.ClientCertificates;

    /// <summary>CA контура доверия — для юнит-проверки конфигурации mTLS.</summary>
    internal X509Certificate2? TrustedCa => _caCert;

    /// <summary>POST на <c>nodeUrl</c> — полный URL эндпоинта выдачи пароля
    /// (<c>https://&lt;узел&gt;:8080/api/etcd/password</c>), тело <c>{"password":...}</c>.
    /// 200 — успех; 4xx/5xx — ошибка С HTTP-кодом (без тела пароля); сеть/таймаут —
    /// ошибка. Пароль не логируется.</summary>
    public async Task<Result> PostPasswordAsync(string nodeUrl, string password, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            using var content = new StringContent(
                JsonSerializer.Serialize(new { password }), Encoding.UTF8, "application/json");
            response = await _http.PostAsync(nodeUrl, content, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Таймаут HttpClient (ct не отменён вызывающим) — без пароля.
            return Result.Failed(new TimeoutException(
                $"neighbor {nodeUrl} password delivery timed out"));
        }
        catch (HttpRequestException e)
        {
            return Result.Failed(new InvalidOperationException(
                $"neighbor {nodeUrl} unreachable: {e.Message}"));
        }

        using (response)
        {
            var code = (int)response.StatusCode;
            if (code == SuccessCode)
                return Result.Success();

            // Ошибка с HTTP-кодом — БЕЗ тела ответа (в нём может быть пароль/детали;
            // 09 §3: 400/409 — отказ стороны узла).
            return Result.Failed(new HttpRequestException(
                $"neighbor {nodeUrl} password delivery rejected: HTTP {code}"));
        }
    }

    /// <summary>GET &lt;nodeUrl&gt;/healthz — открытая грань без клиентского серта
    /// (07-api.md §1, §2; spec.md §4.2 условие 2). Вызывающий передаёт базовый
    /// URL <c>https://&lt;nodeName&gt;:8080</c> без /healthz; при <c>caPem != null</c>
    /// доверие только к этому CA, при <c>null</c> — системное доверие.
    /// 200 — успех; прочий код/сеть — <see cref="Result.Failed"/> с HTTP-кодом
    /// или причиной без тела ответа и секретов.</summary>
    public async Task<Result> GetHealthAsync(string nodeUrl, string? caPem, CancellationToken ct)
    {
        var healthUrl = nodeUrl.TrimEnd('/') + "/healthz";
        X509Certificate2? ca = null;
        HttpClient? perCallHttp = null;
        try
        {
            HttpClient http;
            if (caPem is not null)
            {
                ca = X509Certificate2.CreateFromPem(caPem);
                var handler = new SocketsHttpHandler();
                handler.SslOptions.RemoteCertificateValidationCallback =
                    (_, certificate, _, _) => ValidateChain(certificate, ca);
                perCallHttp = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
                http = perCallHttp;
            }
            else
            {
                http = _healthHttp;
            }

            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, healthUrl);
                response = await http.SendAsync(request, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Result.Failed(new TimeoutException(
                    $"neighbor {healthUrl} health check timed out"));
            }
            catch (HttpRequestException e)
            {
                return Result.Failed(new InvalidOperationException(
                    $"neighbor {healthUrl} health check unreachable: {e.Message}"));
            }

            using (response)
            {
                var code = (int)response.StatusCode;
                return code == SuccessCode
                    ? Result.Success()
                    : Result.Failed(new HttpRequestException(
                        $"neighbor {healthUrl} health check rejected: HTTP {code}"));
            }
        }
        catch (CryptographicException e)
        {
            return Result.Failed(new InvalidOperationException(
                $"neighbor {healthUrl} health check CA invalid: {e.Message}"));
        }
        finally
        {
            perCallHttp?.Dispose();
            ca?.Dispose();
        }
    }

    // Доверие ТОЛЬКО CA контура: серверный серт обязан собираться в цепочку до
    // ClientCaPem (SAN-канонический серверный серт; 00 §1). Системное доверие — нет.
    private bool ValidateServerCertificate(
        object? sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (_caCert is null)
            return errors == SslPolicyErrors.None;
        return ValidateChain(certificate, _caCert);
    }

    private static bool ValidateChain(X509Certificate? certificate, X509Certificate2 ca)
    {
        // Рантайм передаёт X509Certificate2; для построения цепочки нужен он.
        if (certificate is not X509Certificate2 cert2)
            return false;
        using var custom = new X509Chain();
        custom.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        custom.ChainPolicy.CustomTrustStore.Add(ca);
        custom.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return custom.Build(cert2);
    }

    private static X509Certificate2? CreatePemCert(string? certPem, string? keyPem)
    {
        if (string.IsNullOrEmpty(certPem))
            return null;
        return string.IsNullOrEmpty(keyPem)
            ? X509Certificate2.CreateFromPem(certPem)
            : X509Certificate2.CreateFromPem(certPem, keyPem);
    }

    public void Dispose()
    {
        _http.Dispose();
        _healthHttp.Dispose();
        _clientCert?.Dispose();
        _caCert?.Dispose();
        GC.SuppressFinalize(this);
    }
}
