using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Discovery;
using DataCluster.Shared.Etcd.Client;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>
/// Изолированный etcd на сценарий: GUID во всех именах, динамический host-порт,
/// артефакты до удаления, own-only teardown и ассерт чистоты. Харнесс исполняет
/// роль seed: создаёт учётку root с тестовым паролем, включает auth ДО записи
/// ключей конфигурации и дальше работает credentialed-шлюзом. Успешный teardown
/// сначала сверяет множество ключей с <see cref="WrittenKeys"/>, затем один раз
/// удаляет только свой контейнер; при падении окружение сохраняется.
/// </summary>
public sealed class EtcdContainerFixture : IAsyncLifetime
{
    private const string EtcdTestPassword = "it-adminpanel-etcd-pw-4b7d92";

    // Валидное managed-имя etcd-node-<i>-<n> с общим <i> = 00a3 и 16-hex <n>.
    public const string ManagedNodeName = "etcd-node-00a3-7f3c9a21b4e60d58";
    public static readonly string[] ManagedNodeIds =
        ["7f3c9a21b4e60d58", "8f3c9a21b4e60d58", "9f3c9a21b4e60d58"];

    public static string ManagedNodeNameAt(int index)
        => "etcd-node-00a3-" + ManagedNodeIds[index];

    private readonly IContainer _container;
    private readonly EtcdGateway _gateway = CreateGateway();
    private readonly Dictionary<string, string> _keys = new(StringComparer.Ordinal);
    private bool _failed;

    public EtcdContainerFixture()
    {
        RunTag = "dcadm-" + Guid.NewGuid().ToString("N")[..12];
        ContainerName = RunTag + "-etcd";
        ArtifactsDir = "/tmp/datacluster-adminpanel-it-" + RunTag;
        _container = new ContainerBuilder("192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21")
            .WithName(ContainerName)
            .WithCommand(
                "etcd",
                "--name=test",
                "--data-dir=/etcd-data",
                "--listen-client-urls=http://0.0.0.0:2379",
                "--advertise-client-urls=http://127.0.0.1:2379")
            .WithPortBinding(2379, assignRandomHostPort: true)
            // Ryuk не должен удалять контейнер при падении: его сохраняет teardown.
            .WithCleanUp(false)
            .Build();

        (CaPem, CaKeyPem) = TestPki.GenerateCa();
        (ServerCertPem, ServerKeyPem) = TestPki.Issue(
            CaPem, CaKeyPem, "etcdnode", TestPki.ServerAuth,
            ManagedNodeNameAt(0), ManagedNodeNameAt(1), ManagedNodeNameAt(2),
            "etcd-seed", "localhost");
        (ClientCertPem, ClientKeyPem) = TestPki.Issue(
            CaPem, CaKeyPem, "adminpanel", TestPki.ClientAuth, "adminpanel");
        (PanelCertPem, PanelKeyPem) = TestPki.SelfSignedPanel("datacluster-panel");
        Password = "adminpw";
        Network = "datacluster-test-" + RunTag;
        PasswordHash = PasswordHasher.Compute(Password, Network);
    }

    public string RunTag { get; }

    public string ContainerName { get; }

    public string ArtifactsDir { get; }

    public string Endpoint { get; private set; } = "";

    public HashSet<string> WrittenKeys { get; } = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Keys => _keys;

    public string CaPem { get; }

    public string CaKeyPem { get; }

    public string ServerCertPem { get; }

    public string ServerKeyPem { get; }

    public string ClientCertPem { get; }

    public string ClientKeyPem { get; }

    public string PanelCertPem { get; }

    public string PanelKeyPem { get; }

    public string Password { get; }

    public string Network { get; }

    public string PasswordHash { get; }

    public void MarkFailed() => _failed = true;

    public async ValueTask InitializeAsync()
    {
        var sw = Stopwatch.StartNew();
        await _container.StartAsync();
        Endpoint = $"http://127.0.0.1:{_container.GetMappedPublicPort(2379)}";
        Phase("etcd start", sw);

        sw.Restart();
        await WaitReadyAsync();
        await EnableAuthAsync(CancellationToken.None);
        await SeedAsync();
        Phase("etcd seed", sw);
    }

    public async Task PutAsync(string key, string value, CancellationToken ct = default)
    {
        var result = await _gateway.PutAsync(Endpoint, key, value, lease: null, ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        _keys[key] = value;
        WrittenKeys.Add(key);
    }

    public async Task DeleteKeyAsync(string key, CancellationToken ct = default)
    {
        var result = await _gateway.DeleteAsync(Endpoint, key, prefix: false, ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        _keys.Remove(key);
        WrittenKeys.Remove(key);
    }

    public EtcdGateway NewGateway() => CreateGateway();

    private static EtcdGateway CreateGateway()
    {
        var credentials = new EtcdCredentialStore();
        credentials.Set("root", EtcdTestPassword);
        return new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, credentials);
    }

    public async ValueTask DisposeAsync()
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (_failed)
            {
                await CaptureArtifactsAsync("failed");
                await WriteCleanupReadmeAsync();
                return;
            }

            await AssertOnlyWrittenKeysAsync();
            await CaptureArtifactsAsync("success");
            await _container.DisposeAsync();
            await RemoveContainerAsync();
            Phase("etcd teardown", sw);
            AssertContainerRemoved();
        }
        catch
        {
            await CaptureArtifactsAsync("teardown-error");
            await WriteCleanupReadmeAsync();
            throw;
        }
    }

    private async Task WaitReadyAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                using var probe = await http.PostAsync(
                    Endpoint + "/v3/maintenance/status",
                    new StringContent("{}", Encoding.UTF8, "application/json"));
                if (probe.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // etcd ещё поднимается
            }

            await Task.Delay(200);
        }

        throw new InvalidOperationException(
            $"etcd at {Endpoint} did not become ready; artifacts: {ArtifactsDir}");
    }

    // Харнесс в роли seed (спека §6.1): root с тестовым паролем, роль root
    // ДО включения auth (10-etcd-auth.md §6), затем все ключи конфигурации.
    private async Task EnableAuthAsync(CancellationToken ct)
    {
        var add = await _gateway.AuthUserAddAsync(Endpoint, "root", EtcdTestPassword, ct);
        add.IsSuccess.Should().BeTrue(add.Error?.Message);
        var grant = await _gateway.AuthUserGrantRoleAsync(Endpoint, "root", "root", ct);
        grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
        var enable = await _gateway.AuthEnableAsync(Endpoint, ct);
        enable.IsSuccess.Should().BeTrue(enable.Error?.Message);
    }

    private async Task SeedAsync()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await PutAsync("/etcd/config", $$"""{"nodes":3,"created_unix":{{now}}}""");
        for (var k = 0; k < 3; k++)
        {
            var nodeId = ManagedNodeIds[k];
            await PutAsync($"/etcd/nodes/{nodeId}/state", "RUNNING");
            await PutAsync($"/etcd/nodes/{nodeId}/placed_on", "local");
            await PutAsync($"/etcd/nodes/used/{ManagedNodeNameAt(k)}", nodeId);
        }

        await PutAsync($"/etcd/api/{ManagedNodeName}",
            $$"""{"url":"https://{{ManagedNodeName}}:8080","instance":"{{ManagedNodeName}}","since_unix":1759330000}""");
        await PutAsync("/etcd/snapshots",
            """{"state":"OK","last_uploaded_unix":1759330000,"last_object":"etcd/snapshot.db","last_sha256":"abc","size_bytes":2048,"interval_min":60}""");
        await PutAsync("/workers/api_tls/etcdnode", JsonSerializer.Serialize(new
        {
            cert_pem = ServerCertPem,
            key_pem = ServerKeyPem,
            client_ca_pem = CaPem,
            client_ca_key_pem = CaKeyPem,
            updated_unix = 1757000000L,
            updated_by = "etcdnode-seed",
        }));
        await PutAsync("/workers/api_tls/clients/adminpanel", JsonSerializer.Serialize(new
        {
            cert_pem = ClientCertPem,
            key_pem = ClientKeyPem,
            updated_unix = 1757000001L,
            updated_by = "etcdnode",
        }));
        await PutAsync("/settings/adminpanel/auth/passwordHash", PasswordHash);
        await PutAsync("/settings/adminpanel/tls/cert", PanelCertPem);
        await PutAsync("/settings/adminpanel/tls/key", PanelKeyPem);
        await PutAsync("/settings/docker/network", Network);
        await PutAsync("/settings/services/adminpanel/api-client", "true");
    }

    private async Task AssertOnlyWrittenKeysAsync()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prefix in new[] { "/etcd/", "/settings/", "/workers/api_tls/" })
        {
            var result = await _gateway.RangeAsync(Endpoint, prefix, CancellationToken.None);
            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            foreach (var kv in result.Value)
                keys.Add(kv.Key);
        }

        keys.Should().BeEquivalentTo(WrittenKeys);
    }

    private async Task CaptureArtifactsAsync(string reason)
    {
        Directory.CreateDirectory(ArtifactsDir);
        await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "reason.txt"), reason);
        await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "environment.txt"),
            $"runTag={RunTag}\ncontainer={ContainerName}\nendpoint={Endpoint}\nwrittenKeys:\n{string.Join('\n', WrittenKeys.Order())}\n");
        await RunDockerAsync(["inspect", ContainerName], "docker-inspect.txt");
        await RunDockerAsync(["logs", ContainerName], "docker-logs.txt");
        await RunDockerAsync(["ps", "-a"], "docker-ps.txt");
        await RunDockerAsync(["network", "ls"], "docker-network-ls.txt");
        await RunDockerAsync(["volume", "ls"], "docker-volume-ls.txt");
    }

    private async Task WriteCleanupReadmeAsync()
        => await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, "README-cleanup.txt"),
            $"# Ручная зачистка прогона {RunTag}\n"
            + $"docker rm -f {ContainerName}\n"
            + $"# артефакты: {ArtifactsDir}\n"
            + "# удаление — только после разбора логов\n");

    private async Task RunDockerAsync(string[] args, string fileName)
    {
        try
        {
            var psi = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi)!;
            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, fileName), stdout + stderr);
        }
        catch (Exception e)
        {
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDir, fileName), e.ToString());
        }
    }

    private Task RemoveContainerAsync()
        => RunDockerAsync(["rm", "-f", ContainerName], "docker-rm.txt");

    private void AssertContainerRemoved()
    {
        using var process = Process.Start(new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "ps", "-a", "--filter", $"name={ContainerName}", "--format", "{{.Names}}" },
        })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        output.Trim().Should().BeEmpty("own container must be removed after a successful teardown");
    }

    private void Phase(string name, Stopwatch sw)
    {
        if (sw.Elapsed <= TimeSpan.FromSeconds(60))
            return;
        Console.WriteLine($"[PHASE] adminpanel-it: {name} took {sw.Elapsed.TotalSeconds:F0} s");
        _ = CaptureArtifactsAsync($"slow-{name}");
    }
}

/// <summary>Фабрика панели для интеграционных проверок: TestServer + реальный etcd и фейковый API агента.</summary>
public sealed class PanelFactory(string agentUrl, EtcdContainerFixture fixture)
    : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("AdminPanel:Api:Endpoints:0", agentUrl);
        builder.UseSetting("AdminPanel:Api:Tls:client_cert", fixture.ClientCertPem);
        builder.UseSetting("AdminPanel:Api:Tls:client_key", fixture.ClientKeyPem);
        builder.UseSetting("AdminPanel:Api:Tls:client_ca_pem", fixture.CaPem);
        builder.UseSetting("AdminPanel:Auth:password_hash", fixture.PasswordHash);
        builder.UseSetting("AdminPanel:Tls:cert", fixture.PanelCertPem);
        builder.UseSetting("AdminPanel:Tls:key", fixture.PanelKeyPem);
        builder.UseSetting("AdminPanel:Etcd:RefreshIntervalSeconds", "1");
        builder.UseSetting("AdminPanel:Auth:CookieSecurePolicy", "None");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IDiscoveryStore>();
            var discovery = new DiscoveryStore();
            discovery.Replace([new WorkerEndpoint(EtcdContainerFixture.ManagedNodeName, agentUrl, 1759330000)]);
            services.AddSingleton<IDiscoveryStore>(discovery);
        });
    }

    /// <summary>Поднимает TestServer и прогоняет настроечный и etcd-тики один раз.</summary>
    public async Task EnsureRefreshedAsync(CancellationToken ct = default)
    {
        _ = CreateClient();
        var settings = Services.GetRequiredService<DataCluster.AdminPanel.Etcd.Settings.PanelSettingsRefresher>();
        (await settings.RefreshOnceAsync(ct)).IsSuccess.Should().BeTrue();
        var snapshot = Services.GetRequiredService<DataCluster.AdminPanel.Etcd.SnapshotRefresher>();
        (await snapshot.RefreshOnceAsync(ct)).IsSuccess.Should().BeTrue();
    }
}
