using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Tls;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.IntegrationTests.Services;

// Живые интеграции процесса K (arch/etcdnode/processes/k-worker-server-cert.md
// §1–§4): атрибутированный контейнер в сети контура → панельный POST на любом
// живом агенте (условный txn адресуется лидеру etcd) → отдельный серверный
// серт контейнера → главный CA и
// mTLS-доверие к существующему клиентскому серту панели. Каждый сценарий
// создаёт и удаляет ТОЛЬКО свой GUID-контейнер и точный ключ etcd; сеть
// фикстуры env.NetworkName не трогается.
[Collection(EtcdNodeServicesCollection.Name)]
public sealed class WorkerServerCertLiveTests(EtcdNodeServicesEnvironment env)
{
    private static string WorkerKey(string instance)
        => $"/workers/api_tls/servers/s3worker/{instance}";

    private async Task<IContainer> StartWorkerContainerAsync(
        string guid, CancellationToken ct)
    {
        var container = new ContainerBuilder(EtcdNodeServicesEnvironment.ProbeImage)
            .WithName($"s3worker-{guid}")
            .WithNetwork(env.NetworkName)
            .WithLabel("datacluster.managed", "true")
            .WithLabel("datacluster.worker.type", "s3worker")
            .WithLabel("datacluster.worker.instance", guid)
            .Build();
        await container.StartAsync(ct);
        return container;
    }

    private async Task DeleteExactKeyAsync(string key)
    {
        var deleted = await env.Gateway.DeleteAsync(
            env.Endpoint, key, prefix: false, CancellationToken.None);
        deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
        var read = await env.Gateway.GetAsync(
            env.Endpoint, key, CancellationToken.None);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        read.Value.Should().BeNull($"{key} must be removed by scenario teardown");
    }

    // Панельный POST (07-api.md §2) принимает любой живой агент; агент сам
    // адресует условный txn клиентскому URL лидера etcd. Discovery
    // фактически опубликованных API-портов через docker inspect и ретрай по
    // ним до 200 в рамках бюджета ≤ 30 с, без фиксированного sleep.
    private async Task<string> PostPanelServerCertAsync(
        string adminCertPem, string adminKeyPem, CancellationToken ct)
    {
        await using var engine = new DockerEngineFactory();
        await using var docker = engine.Create("unix:///var/run/docker.sock");
        using var ca = X509Certificate2.CreateFromPem(env.ApiCaPem);
        using var adminCert = TlsMaterial.LoadPemPair(adminCertPem, adminKeyPem);
        using var handler = new HttpClientHandler
        {
            ClientCertificates = { adminCert },
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert is X509Certificate2 c && TlsChain.ValidateChain(c, ca),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };

        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        string? body = null;
        var attempts = new List<string>();
        var ports = new List<int>();
        while (body is null && DateTimeOffset.UtcNow < deadline)
        {
            // Порты публикуются не одновременно: каждый проход перечитывает docker-факт.
            ports = await DiscoverApiPortsAsync(docker, ct);
            if (ports.Count == 0)
            {
                attempts.Add("discovery: no published 8080 host ports yet");
                continue;
            }

            foreach (var port in ports)
            {
                if (DateTimeOffset.UtcNow >= deadline)
                    break;
                try
                {
                    using var resp = await http.PostAsync(
                        $"https://localhost:{port}/api/admin-panel/workers/s3worker/server-cert",
                        null, ct);
                    var content = await resp.Content.ReadAsStringAsync(ct);
                    if (resp.StatusCode == HttpStatusCode.OK)
                    {
                        body = content;
                        break;
                    }

                    // 503 (лидер etcd не определён или transient-ошибка) — повтор по следующему порту.
                    attempts.Add($"{port}: {(int)resp.StatusCode} {SafeDetail(content)}");
                }
                catch (Exception e) when (!ct.IsCancellationRequested
                                          && e is HttpRequestException or IOException or TaskCanceledException)
                {
                    // узел ещё не слушает / временный отказ — ретрай по следующему порту
                    attempts.Add($"{port}: {e.GetType().Name}");
                }
            }
        }

        body.Should().NotBeNull(
            $"a live EtcdNode agent must answer POST within 30 s; ports=[{string.Join(",", ports)}]; "
            + $"last attempts=[{string.Join("; ", attempts.TakeLast(12))}]");
        return body!;
    }

    private async Task<List<int>> DiscoverApiPortsAsync(IDockerEngine docker, CancellationToken ct)
    {
        var nodesResult = await docker.ListContainersAsync(env.ObjectPrefix, all: true, ct);
        nodesResult.IsSuccess.Should().BeTrue(nodesResult.Error?.Message);
        var ports = new List<int>();
        foreach (var c in nodesResult.Value)
        {
            var inspectResult = await docker.InspectContainerAsync(c.Id, ct);
            inspectResult.IsSuccess.Should().BeTrue(inspectResult.Error?.Message);
            foreach (var p in inspectResult.Value.Ports
                         .Where(p => p.ContainerPort == 8080 && p.HostPort > 0))
                if (!ports.Contains(p.HostPort))
                    ports.Add(p.HostPort);
        }

        return ports;
    }

    // В диагностику ретрая не попадают PEM/закрытые ключи.
    private static string SafeDetail(string content)
    {
        if (content.Contains("PRIVATE KEY", StringComparison.Ordinal)
            || content.Contains("BEGIN CERTIFICATE", StringComparison.Ordinal))
            return "<redacted>";
        var singleLine = content.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= 160 ? singleLine : singleLine[..160] + "...";
    }

    private async Task<ApiTlsWorkerServerMaterial> WaitWorkerMaterialAsync(
        string key, CancellationToken ct)
    {
        ApiTlsWorkerServerMaterial? material = null;
        await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
        {
            var read = await env.Gateway.GetAsync(env.Endpoint, key, ct);
            read.IsSuccess.Should().BeTrue(read.Error?.Message);
            material = read.Value is { } kv ? ApiTlsJson.ParseWorkerServer(kv.Value) : null;
            return material is not null;
        }, $"worker server cert {key}");
        return material!;
    }

    // Телеметрия своего контейнера снимается в teardown ДО его удаления.
    private static async Task CaptureOwnTelemetryAsync(string containerName, string guid)
    {
        try
        {
            var telemetryDir = "/tmp/datacluster-stage4-checks";
            Directory.CreateDirectory(telemetryDir);
            var prefix = $"t6-{guid}";
            await ShellCaptureAsync($"logs --tail 20000 {containerName}",
                Path.Combine(telemetryDir, prefix + ".log"));
            await ShellCaptureAsync($"inspect {containerName}",
                Path.Combine(telemetryDir, prefix + ".inspect.json"));
        }
        catch
        {
            // телеметрия — лучшее усилие, teardown продолжается
        }
    }

    private static async Task ShellCaptureAsync(string args, string file)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        await Task.WhenAll(stdoutTask, stderrTask);
        if (process.ExitCode == 0)
            await File.WriteAllTextAsync(file, await stdoutTask, CancellationToken.None);
    }

    private static async Task AssertContainerAbsentAsync(string containerName)
    {
        var present = await ShellExistsAsync($"inspect {containerName}");
        present.Should().BeFalse($"{containerName} must be removed by scenario teardown");
    }

    private static async Task<bool> ShellExistsAsync(string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        await Task.WhenAll(stdoutTask, stderrTask);
        return process.ExitCode == 0;
    }

    // Шаги teardown независимы: отказ одного (etcd, docker) не отменяет остальные.
    private async Task CleanupScenarioAsync(
        string name, string guid, string key, IContainer? container)
    {
        Exception? failure = null;
        try
        {
            if (container is not null)
                await CaptureOwnTelemetryAsync(name, guid);
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        try
        {
            await DeleteExactKeyAsync(key);
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        try
        {
            if (container is not null)
                await container.DisposeAsync();
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        try
        {
            await AssertContainerAbsentAsync(name);
        }
        catch (Exception e)
        {
            failure ??= e;
        }

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // 5. Панельный POST на любом живом агенте выпускает отдельный серт атрибутированного
    // контейнера из главного CA; IssueForWorkerAsync отдаёт ca_pem без закрытого
    // CA-материала и тот же серт, прочитанный из etcd.
    [Fact]
    public async Task Live_PanelPost_SeparateCertsChainToMainCa_AndNoCaKeyLeak()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..12];
        var name = $"s3worker-{guid}";
        var key = WorkerKey(guid);
        var (adminCertPem, adminKeyPem) =
            Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel");
        IContainer? container = null;
        try
        {
            container = await StartWorkerContainerAsync(guid, ct);

            var body = await PostPanelServerCertAsync(adminCertPem, adminKeyPem, ct);
            body.Should().NotContain("PRIVATE KEY");
            body.Should().NotContain("BEGIN CERTIFICATE");
            using (var doc = JsonDocument.Parse(body))
            {
                doc.RootElement.GetProperty("type").GetString().Should().Be("s3worker");
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                var item = doc.RootElement.GetProperty("items").EnumerateArray()
                    .Single(i => i.GetProperty("instance").GetString() == guid);
                item.GetProperty("generated").GetBoolean().Should().BeTrue();
                item.GetProperty("updated_unix").GetInt64().Should().BeGreaterThan(0);
            }

            var material = await WaitWorkerMaterialAsync(key, ct);
            material.UpdatedBy.Should().Be("etcdnode");
            using var ca = X509Certificate2.CreateFromPem(env.ApiCaPem);
            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            ApiTlsValidator.IsWorkerServer(cert, ca, name, DateTimeOffset.UtcNow)
                .Should().BeTrue($"CN/SAN must be {name}");

            var leaderUrls = Enumerable.Range(1, 3)
                .Select(i => $"http://{env.NodeName(i)}:2379").ToHashSet(StringComparer.Ordinal);
            var gateway = new LeaderUrlRewritingGateway(env.Gateway, leaderUrls, env.Endpoint);
            var issuer = new WorkerServerCertIssuer(
                gateway, [env.Endpoint],
                (_, _) => Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(
                    [new WorkerContainerInfo(guid, name)])),
                TimeProvider.System, NullLogger<WorkerServerCertIssuer>.Instance);

            var issued = await issuer.IssueForWorkerAsync("s3worker", guid, ct);
            issued.IsSuccess.Should().BeTrue(issued.Error?.Message);
            issued.Value.CaPem.Should().Be(env.ApiCaPem);
            issued.Value.CaPem.Should().NotContain("PRIVATE KEY");
            issued.Value.CertPem.Should().Be(material.CertPem);
            issued.Value.KeyPem.Should().Be(material.KeyPem);
            issued.Value.UpdatedUnix.Should().Be(material.UpdatedUnix);
        }
        finally
        {
            await CleanupScenarioAsync(name, guid, key, container);
        }
    }

    // 6. Независимый сценарий: серверный серт своего контейнера принимает
    // существующий клиентский серт панели из общего CA и отклоняет лист чужого CA.
    [Fact]
    public async Task Live_ChildServerCert_AcceptsExistingPanelClientCert_OverMtls()
    {
        var ct = TestContext.Current.CancellationToken;
        var guid = Guid.NewGuid().ToString("N")[..12];
        var name = $"s3worker-{guid}";
        var key = WorkerKey(guid);
        var (adminCertPem, adminKeyPem) =
            Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel");
        IContainer? container = null;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task? serverTask = null;
        try
        {
            container = await StartWorkerContainerAsync(guid, ct);
            var body = await PostPanelServerCertAsync(adminCertPem, adminKeyPem, ct);
            body.Should().NotContain("PRIVATE KEY");
            body.Should().NotContain("BEGIN CERTIFICATE");
            using (var doc = JsonDocument.Parse(body))
            {
                doc.RootElement.GetProperty("generated").GetBoolean().Should().BeTrue();
                doc.RootElement.GetProperty("items").EnumerateArray()
                    .Any(i => i.GetProperty("instance").GetString() == guid
                              && i.GetProperty("generated").GetBoolean())
                    .Should().BeTrue();
            }

            var material = await WaitWorkerMaterialAsync(key, ct);
            using var serverCa = TlsMaterial.LoadPem(env.ApiCaPem);
            var acceptedClientCns = new List<string>();
            var rejectedClientCount = 0;
            using var serverCert = TlsMaterial.LoadPemPair(material.CertPem, material.KeyPem);
            var serverOptions = new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12,
            };
            bool ValidateClientCertificate(
                object? sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
            {
                if (certificate is X509Certificate2 c && TlsChain.ValidateChain(c, serverCa))
                {
                    acceptedClientCns.Add(c.Subject);
                    return true;
                }

                rejectedClientCount++;
                return false;
            }

            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            serverTask = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    using var tcp = await listener.AcceptTcpClientAsync(cts.Token);
                    using var ssl = new SslStream(
                        tcp.GetStream(), leaveInnerStreamOpen: false, ValidateClientCertificate);
                    try
                    {
                        await ssl.AuthenticateAsServerAsync(serverOptions, cts.Token);
                        var buffer = new byte[1];
                        var read = await ssl.ReadAsync(buffer, cts.Token);
                        if (read > 0)
                            await ssl.WriteAsync(buffer.AsMemory(0, 1), cts.Token);
                    }
                    catch (Exception e) when (e is AuthenticationException
                                                 or IOException
                                                 or OperationCanceledException)
                    {
                        // чужой клиентский лист отклонён на handshake — продолжаем слушать
                    }
                }
            }, ct);

            // Существующий серт панели CN panel из общего CA — без перевыпуска.
            var panelAccepted = await TryEchoHandshakeAsync(
                port, env.ClientCertPem, env.ClientKeyPem, env.ApiCaPem, ct);
            panelAccepted.Should().BeTrue("existing panel client cert must be accepted");
            acceptedClientCns.Should().Contain(cn => cn.Contains("CN=panel", StringComparison.Ordinal));

            // Клиентский лист из чужого CA — отклонён.
            var foreign = Api.TestPki.GenerateCa("foreign");
            var (foreignCert, foreignKey) = Api.TestPki.IssueCertificate(
                foreign.CaPem, foreign.CaKeyPem, "intruder");
            var intruderAccepted = false;
            try
            {
                intruderAccepted = await TryEchoHandshakeAsync(
                    port, foreignCert, foreignKey, env.ApiCaPem, ct);
            }
            catch (Exception e) when (e is AuthenticationException or IOException)
            {
                // ожидаемый отказ TLS
            }

            intruderAccepted.Should().BeFalse("client leaf from foreign CA must be rejected");
            rejectedClientCount.Should().BeGreaterThan(0);
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            Exception? serverStopFailure = null;
            if (serverTask is not null)
            {
                try
                {
                    await serverTask;
                }
                catch (Exception e) when (e is OperationCanceledException
                                             or SocketException
                                             or ObjectDisposedException)
                {
                    // ожидаемое завершение AcceptTcpClientAsync при остановке слушателя
                }
                catch (Exception e)
                {
                    // неожиданная ошибка из тела сервера не маскируется, но чистка выполняется
                    serverStopFailure = e;
                }
            }

            try
            {
                await CleanupScenarioAsync(name, guid, key, container);
            }
            finally
            {
                if (serverStopFailure is not null)
                    ExceptionDispatchInfo.Capture(serverStopFailure).Throw();
            }
        }
    }

    private static async Task<bool> TryEchoHandshakeAsync(
        int port, string clientCertPem, string clientKeyPem, string caPem, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
        using var ca = TlsMaterial.LoadPem(caPem);
        using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false,
            (_, certificate, _, _) => certificate is X509Certificate2 c
                                      && TlsChain.ValidateChain(c, ca));
        using var clientCert = TlsMaterial.LoadPemPair(clientCertPem, clientKeyPem);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            ClientCertificates = [clientCert],
            EnabledSslProtocols = SslProtocols.Tls12,
        }, ct);
        await ssl.WriteAsync(new byte[] { 42 }, ct);
        var buffer = new byte[1];
        var read = await ssl.ReadAsync(buffer, ct);
        return read == 1 && buffer[0] == 42;
    }

    // Обёртка над env.Gateway: внутренние DNS-имена узлов фикстуры в хост-процессе
    // не резолвятся, поэтому мутации лидера и localhost переадресуются на
    // фактический host-эндпоинт env.Endpoint.
    private sealed class LeaderUrlRewritingGateway(
        IEtcdGateway inner, IReadOnlySet<string> leaderUrls, string targetEndpoint)
        : IEtcdGateway
    {
        private string Rewrite(string endpoint)
            => endpoint == "http://localhost:2379" || leaderUrls.Contains(endpoint)
                ? targetEndpoint
                : endpoint;

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => inner.RangeAsync(Rewrite(endpoint), prefix, ct);

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => inner.GetAsync(Rewrite(endpoint), key, ct);

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
            => inner.PutAsync(Rewrite(endpoint), key, value, lease, ct);

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => inner.DeleteAsync(Rewrite(endpoint), keyOrPrefix, prefix, ct);

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => inner.TxnAsync(Rewrite(endpoint), req, ct);

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => inner.LeaseGrantAsync(Rewrite(endpoint), ttlSec, ct);

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseRevokeAsync(Rewrite(endpoint), lease, ct);

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseKeepaliveAsync(Rewrite(endpoint), lease, ct);

        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => inner.SnapshotSaveAsync(Rewrite(endpoint), ct);

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => inner.StatusAsync(Rewrite(endpoint), ct);

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => inner.MemberListAsync(Rewrite(endpoint), ct);

        public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => inner.MemberAddAsync(Rewrite(endpoint), peerUrls, isLearner, name, ct);

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberRemoveAsync(Rewrite(endpoint), memberId, ct);

        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberPromoteAsync(Rewrite(endpoint), memberId, ct);

        public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
            => inner.MoveLeaderAsync(Rewrite(endpoint), targetMemberId, ct);

        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => inner.AlarmAsync(Rewrite(endpoint), ct);

        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => inner.CompactAsync(Rewrite(endpoint), revision, ct);

        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => inner.DefragmentAsync(Rewrite(endpoint), ct);
    }
}
