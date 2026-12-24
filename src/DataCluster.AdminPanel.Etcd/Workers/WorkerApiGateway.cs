using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Workers;

/// <summary>
/// Шлюз в API агентов EtcdNode: URL резолвит по последнему списку discovery
/// (IDiscoveryStore). Сетевой сбой/таймаут/401-403 агента (mTLS) — следующий
/// endpoint (failover); ответ любого прочего статуса — результат; живых нет —
/// WorkerApiUnavailableException (503 панели, cookie-сессия не гасится).
/// </summary>
public sealed class WorkerApiGateway(
    IOptions<WorkerApiOptions> options,
    IHttpClientFactory factory,
    IDiscoveryStore discovery) : IWorkerApiGateway
{
    public const string HttpClientName = "workers";

    private const string JsonContentType = "application/json";

    public async Task<WorkerApiResult> SendAsync(
        HttpMethod method, string path, object? body, string? requestedBy, CancellationToken ct)
    {
        var ordered = OrderedEndpoints();
        if (ordered.Length == 0)
            throw new WorkerApiUnavailableException(WorkerNames.EtcdNode);

        using var client = CreateClient();
        foreach (var endpoint in ordered)
        {
            if (!TryEndpointUri(endpoint, out var baseUri))
                continue;
            try
            {
                using var response = await SendCoreAsync(client, baseUri, method, path, body, requestedBy, ct);
                if (IsAgentAuthFailure((int)response.StatusCode))
                    continue;
                var responseBody = await response.Content.ReadAsStringAsync(ct);
                return new WorkerApiResult((int)response.StatusCode, responseBody);
            }
            catch (HttpRequestException)
            {
                // сетевой сбой этого URL — следующий живой ключ
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // таймаут этого URL — следующий живой ключ
            }
        }

        throw new WorkerApiUnavailableException(WorkerNames.EtcdNode);
    }

    public async Task<WorkerApiResult> SendToAsync(
        string instanceId, HttpMethod method, string path, object? body, string? requestedBy, CancellationToken ct)
    {
        var endpoint = OrderedEndpoints().FirstOrDefault(e => e.InstanceId == instanceId)
            ?? throw new WorkerApiUnavailableException(instanceId);
        if (!TryEndpointUri(endpoint, out var baseUri))
            throw new WorkerApiUnavailableException(instanceId);

        using var client = CreateClient();
        try
        {
            using var response = await SendCoreAsync(client, baseUri, method, path, body, requestedBy, ct);
            if (IsAgentAuthFailure((int)response.StatusCode))
                throw new WorkerApiUnavailableException($"{instanceId} rejected mTLS client certificate");
            return new WorkerApiResult((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new WorkerApiUnavailableException(instanceId);
        }
    }

    private HttpClient CreateClient()
    {
        var client = factory.CreateClient(HttpClientName);
        var seconds = options.Value.TimeoutSec;
        if (seconds > 0)
            client.Timeout = TimeSpan.FromSeconds(seconds);
        return client;
    }

    private WorkerEndpoint[] OrderedEndpoints()
        => [.. discovery.Current.OrderBy(e => e.InstanceId, StringComparer.Ordinal)];

    private static bool TryEndpointUri(WorkerEndpoint endpoint, out Uri? baseUri)
        => Uri.TryCreate(endpoint.Url, UriKind.Absolute, out baseUri)
            && baseUri.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrEmpty(baseUri.Host);

    // Агент отвечает 401 при отсутствии/невалидности клиентского серта
    // (arch/etcdnode/07-api.md §1). Для панели это «mTLS недоступен» → 503,
    // а не 401 её собственной cookie-сессии.
    private static bool IsAgentAuthFailure(int statusCode)
        => statusCode is 401 or 403;

    private static async Task<HttpResponseMessage> SendCoreAsync(
        HttpClient client, Uri? baseUri, HttpMethod method, string path,
        object? body, string? requestedBy, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, new Uri(baseUri!, path));
        if (requestedBy is not null)
            request.Headers.Add("X-Requested-By", requestedBy);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(JsonContentType);
        }

        return await client.SendAsync(request, ct);
    }
}
