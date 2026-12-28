using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;
using DataCluster.Shared.Tls;

namespace DataCluster.S3Worker.Core;

public sealed record ServerCertPayload(
    [property: JsonPropertyName("cert_pem")] string CertPem,
    [property: JsonPropertyName("key_pem")] string KeyPem,
    [property: JsonPropertyName("ca_pem")] string CaPem,
    [property: JsonPropertyName("updated_unix")] long UpdatedUnix);

public sealed record DiscoveryNode(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("instance")] string Instance);

// Терминальный отказ запроса серверного серта (400), в отличие от транзиентных 503/сетевых отказов.
public sealed class ServerCertRejectedException(string message) : ApplicationException(message);

// Клиентская сторона канала 3 (S3Worker → EtcdNode, arch/etcdnode/07-api.md §2–§3):
// mTLS по клиентскому серту из env, доверие серверу EtcdNode по ca_pem из env,
// открытый discovery и получение серверного серта своего контейнера.
public static class EtcdChannel3Client
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static HttpClientHandler CreateHandler(S3WorkerOptions options)
    {
        var clientCert = TlsMaterial.LoadPemPair(options.ClientCertPem, options.ClientKeyPem);
        var ca = TlsMaterial.LoadPem(options.ClientCaPem);
        var handler = new HttpClientHandler
        {
            SslProtocols = SslProtocols.None,
            ServerCertificateCustomValidationCallback = (_, cert, _, _) => TlsChain.ValidateChain(cert, ca),
        };
        handler.ClientCertificates.Add(clientCert);
        return handler;
    }

    public static HttpClient CreateHttpClient(S3WorkerOptions options)
        => new(CreateHandler(options)) { Timeout = TimeSpan.FromSeconds(10) };

    public static async ValueTask<Result<IReadOnlyList<DiscoveryNode>>> DiscoverAsync(
        HttpClient http, IEnumerable<string> etcdNodes, CancellationToken ct)
    {
        Exception? lastError = null;
        foreach (var node in etcdNodes)
        {
            try
            {
                using var response = await http.GetAsync($"{node.TrimEnd('/')}/api/discovery/nodes", ct);
                if (!response.IsSuccessStatusCode)
                {
                    lastError = new ApplicationException(
                        $"discovery nodes unavailable: {(int)response.StatusCode}");
                    continue;
                }

                var json = await response.Content.ReadAsStringAsync(ct);
                var nodes = JsonSerializer.Deserialize<List<DiscoveryNode>>(json, JsonOptions);
                if (nodes is null || nodes.Count == 0)
                {
                    lastError = new ApplicationException("discovery nodes unavailable: empty list");
                    continue;
                }

                return Result<IReadOnlyList<DiscoveryNode>>.Success(nodes);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                lastError = e;
            }
        }

        return Result<IReadOnlyList<DiscoveryNode>>.Failed(
            new ApplicationException("discovery nodes unavailable", lastError));
    }

    public static async ValueTask<Result<ServerCertPayload>> RequestServerCertAsync(
        HttpClient http, string baseUrl, string instance, CancellationToken ct)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { instance }, JsonOptions);
            using var response = await http.PostAsync(
                $"{baseUrl.TrimEnd('/')}/api/s3worker/server-cert",
                new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var status = (int)response.StatusCode;
            if (status == 400)
                return Result<ServerCertPayload>.Failed(
                    new ServerCertRejectedException("server-cert request rejected: 400"));
            if (status == 503)
                return Result<ServerCertPayload>.Failed(
                    new ApplicationException("server-cert unavailable: 503"));
            if (!response.IsSuccessStatusCode)
                return Result<ServerCertPayload>.Failed(
                    new ApplicationException($"server-cert unavailable: {status}"));

            var json = await response.Content.ReadAsStringAsync(ct);
            var payload = JsonSerializer.Deserialize<ServerCertPayload>(json, JsonOptions);
            if (payload is null || string.IsNullOrWhiteSpace(payload.CertPem)
                || string.IsNullOrWhiteSpace(payload.KeyPem) || string.IsNullOrWhiteSpace(payload.CaPem))
            {
                return Result<ServerCertPayload>.Failed(
                    new ApplicationException("server-cert response is incomplete"));
            }

            // Материал серта валидируется до bind'а в WorkerStartup; PEM не логируется.
            return Result<ServerCertPayload>.Success(payload);
        }
        catch (JsonException)
        {
            // Тело ответа (возможно с PEM) в ошибку и логи не попадает.
            return Result<ServerCertPayload>.Failed(
                new ApplicationException("server-cert response is invalid JSON"));
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Result<ServerCertPayload>.Failed(
                new ApplicationException("server-cert request failed", e));
        }
    }
}
