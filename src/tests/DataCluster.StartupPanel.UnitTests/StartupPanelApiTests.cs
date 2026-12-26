using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

// HTTP-контракт StartupPanel: etcdPassword проходит PUT/GET и ZIP export
// (arch/startup-panel/02-api.md §2, 04-tls-zip.md §2).
public class StartupPanelApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public StartupPanelApiTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private static object Payload(string etcdPassword) => new
    {
        network = "dc-net",
        nodeCount = 3,
        tlsMode = "Generate",
        password = "secret",
        etcdPassword,
        docker = new { connectionType = "Unix", endpoint = "unix:///var/run/docker.sock" },
    };

    [Fact]
    public async Task PutStartup_WithEtcdPassword_StoresInMemory_AndGetReturnsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        (await client.PutAsJsonAsync("/api/startup", Payload("etcd-secret"), ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var get = await client.GetFromJsonAsync<JsonElement>("/api/startup", ct);
        get.GetProperty("etcdPassword").GetString().Should().Be("etcd-secret");
    }

    [Fact]
    public async Task PutStartup_EmptyEtcdPassword_IsAllowed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        (await client.PutAsJsonAsync("/api/startup", Payload(""), ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Export_ContainsEtcdPassword_InSettingsJson()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        (await client.PutAsJsonAsync("/api/startup", Payload("etcd-secret"), ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var bytes = await client.GetByteArrayAsync("/api/export", ct);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("settings.json")!.Open());
        (await reader.ReadToEndAsync(ct)).Should().Contain("\"etcdPassword\":\"etcd-secret\"");
    }

    [Fact]
    public async Task GetStartup_IncludesTlsPresent()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var get = await client.GetFromJsonAsync<JsonElement>("/api/startup", ct);
        get.GetProperty("tlsPresent").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task GetState_Idle_ReturnsContourAliveFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var state = await client.GetFromJsonAsync<JsonElement>("/api/state", ct);
        state.GetProperty("run").GetString().Should().Be("Idle");
        state.GetProperty("contourAlive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task GetState_CompletedWithoutMatchingNode_ReturnsContourAliveFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        var runState = _factory.Services.GetRequiredService<StartupRunState>();
        runState.BeginRun();
        runState.SetIdentity(new ContourIdentity("dead", "dc-absent-net", new DockerSettings()));
        runState.CompleteAlreadyRunning("уже запущено");
        try
        {
            using var client = _factory.CreateClient();
            var state = await client.GetFromJsonAsync<JsonElement>("/api/state", ct);
            state.GetProperty("run").GetString().Should().Be("Completed");
            state.GetProperty("contourAlive").GetBoolean().Should().BeFalse();
        }
        finally
        {
            runState.ResetToIdle();
        }
    }
}
