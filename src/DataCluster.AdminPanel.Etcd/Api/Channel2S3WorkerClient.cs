using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>Не-2xx ответ S3Worker канала 2: статус и тело пробрасываются как есть.</summary>
public sealed class Channel2AgentException(int statusCode, string body)
    : Exception($"S3Worker agent responded {statusCode}")
{
    public int StatusCode { get; } = statusCode;

    public string Body { get; } = body;
}

/// <summary>Клиент канала 2: прямые вызовы /api/* S3Worker по адресам канала 1.</summary>
public interface IChannel2S3WorkerClient
{
    Task<WorkerApiResult> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct);
}

/// <summary>
/// Вызовы S3Worker по mTLS CN adminpanel на ACTIVE-адреса канала 1 с failover
/// (arch/adminpanel/processes/o-s3-worker-channel2.md §2–§3). Тела ответов,
/// секреты и детали отказа канала 1 в логи не пишутся.
/// </summary>
public sealed class Channel2S3WorkerClient(
    IChannel1WorkerClient channel1,
    WorkerAddressSelector selector,
    IHttpClientFactory factory,
    IOptions<WorkerApiOptions> options) : IChannel2S3WorkerClient
{
    public const string HttpClientName = "s3workers";

    private const string JsonContentType = "application/json";
    private const string WorkerType = "s3worker";

    public async Task<WorkerApiResult> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        IReadOnlyList<WorkerAddressStatusItem> items;
        try
        {
            items = await channel1.GetWorkersAsync(WorkerType, ct);
        }
        catch (Exception e) when (e is Channel1AgentException or Channel1ResponseFormatException)
        {
            throw new WorkerApiUnavailableException("channel 1 unavailable for s3worker addresses");
        }

        var ordered = selector.Select(items);
        if (ordered.Count == 0)
            throw new WorkerApiUnavailableException("no active s3worker addresses");

        using var client = CreateClient();
        foreach (var address in ordered)
        {
            try
            {
                using var response = await SendCoreAsync(
                    client, new Uri(address.Address), method, path, body, ct);
                var status = (int)response.StatusCode;
                if (IsAgentAuthFailure(status))
                    continue;
                var responseBody = await response.Content.ReadAsStringAsync(ct);
                if (status >= 400)
                    throw new Channel2AgentException(status, responseBody);
                return new WorkerApiResult(status, responseBody);
            }
            catch (HttpRequestException)
            {
                // сетевой сбой этого адреса — следующий ACTIVE-адрес
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // таймаут этого адреса — следующий ACTIVE-адрес
            }
        }

        throw new WorkerApiUnavailableException("no reachable s3worker addresses");
    }

    private HttpClient CreateClient()
    {
        var client = factory.CreateClient(HttpClientName);
        var seconds = options.Value.TimeoutSec;
        if (seconds > 0)
            client.Timeout = TimeSpan.FromSeconds(seconds);
        return client;
    }

    // 401/403 от воркера означает отказ mTLS, а не прикладной ответ: failover
    // на следующий адрес (arch/adminpanel/processes/o-s3-worker-channel2.md §3).
    private static bool IsAgentAuthFailure(int statusCode)
        => statusCode is 401 or 403;

    private static async Task<HttpResponseMessage> SendCoreAsync(
        HttpClient client, Uri baseUri, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, new Uri(baseUri, path));
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(JsonContentType);
        }

        return await client.SendAsync(request, ct);
    }
}
