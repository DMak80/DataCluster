using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.App.Api;

namespace DataCluster.EtcdNode.UnitTests.App;

public class WorkerApiCertReaderTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"kvs":[]}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    [Fact]
    public async Task ReadAsync_UsesEtcdnodeCertKey_OnLocalEndpoint()
    {
        var handler = new FakeHandler();
        using var http = new HttpClient(handler);

        var result = await WorkerApiCertReader.ReadAsync(
            http, "http://localhost:2379", "etcdnode", CancellationToken.None);

        result.Status.Should().Be(ManagedCertStatus.Missing);
        var body = JsonDocument.Parse(handler.RequestBody!).RootElement;
        Encoding.UTF8.GetString(Convert.FromBase64String(body.GetProperty("key").GetString()!))
            .Should().Be("/workers/api_tls/etcdnode");
    }

    [Fact]
    public async Task ReadAsync_EndpointsOverload_CompletesBeforeDisposingHttpClient()
    {
        // N5: using var http в async-методе живёт до завершения await;
        // иначе HttpClient освобождается до ответа и чтение падает/даёт Unreachable.
        var handler = new FakeHandler();

        var result = await WorkerApiCertReader.ReadAsync(
            ["http://localhost:2379"], "etcdnode", CancellationToken.None, handler);

        result.Status.Should().Be(ManagedCertStatus.Missing);
        handler.RequestBody.Should().NotBeNull("the request must be sent before the client is disposed");
    }
}
