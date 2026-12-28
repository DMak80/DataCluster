using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using Microsoft.Extensions.DependencyInjection;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>Интеграционный сценарий Д4: заявка etcd-backup кластера через
/// прикладной API S3Worker → каноническая запись скалярных ключей домена
/// (/s3/clusters/&lt;C&gt;/endpoints, nodes/&lt;I&gt;/state, placed_on) → живой
/// экспортёр EtcdNode выгружает DR-слепок (/etcd/snapshots = OK) → алерты
/// etcd-snapshot-export-failed / etcd-snapshot-export-stale закрыты.
/// Контур own-only: живой EtcdNode из LiveEtcdNodeFixture + собственный
/// контейнер S3Worker с GUID-именем и меткой прогона; телеметрия до удаления,
/// при падении объекты сохраняются для разбора (AGENTS.testing.md).</summary>
public sealed class EtcdBackupOrderIntegrationTests
{
    private const string SnapshotKey = "/etcd/snapshots";
    private const string FailedAlert = "etcd-snapshot-export-failed";
    private const string StaleAlert = "etcd-snapshot-export-stale";

    [Fact]
    public async Task OrderEtcdBackup_SnapshotExportOk_AlertsClosed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = new LiveEtcdNodeFixture(withDockerSocket: true);
        await using var worker = new EtcdBackupS3WorkerHarness(fixture);
        try
        {
            await fixture.InitializeAsync();
            // Фикстура сидит /etcd/snapshots = OK для других сценариев; сбрасываем
            // статус, чтобы живой экспортёр писал его сам из real-цели.
            var deleted = await fixture.Gateway.DeleteAsync(
                fixture.EtcdEndpoint, SnapshotKey, prefix: false, ct);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);

            await using var panel = new LivePanelFactory(fixture);
            await panel.EnsureRefreshedAsync(ct);
            var store = panel.Services.GetRequiredService<ISnapshotStore>();
            // Панель на хосте уже зафиксировала discovery-адрес; теперь
            // переписываем его для контейнера S3Worker.
            await RewriteDiscoveryUrlForWorkerAsync(fixture, ct);
            await WaitSnapshotStatusAsync(fixture, "FAILED", 30, ct);
            (await panel.Services.GetRequiredService<SnapshotRefresher>().RefreshOnceAsync(ct))
                .IsSuccess.Should().BeTrue();
            store.Current!.Alerts.Should().Contain(a => a.Kind == FailedAlert,
                "до заказа кластера выгрузка слепка недоступна");
            store.Current!.Alerts.Should().Contain(a => a.Kind == StaleAlert,
                "до заказа кластера нет успешной выгрузки");

            await worker.StartAsync(ct);

            var body = $$$"""
                {"name":"{{{worker.ClusterName}}}","platform":"owns3","etcdBackup":true,
                 "instances":[{"name":"n1","placement":{"docker_host":"local"},
                               "resources":{"cpu":"1","mem":"1Gi","disk":"10Gi"}}]}
                """;
            using var admin = worker.CreateAdminHttpClient();
            using var response = await admin.PostAsync(
                "/api/s3/clusters", new StringContent(body, Encoding.UTF8, "application/json"), ct);
            response.StatusCode.Should().Be(HttpStatusCode.Created,
                "заказ etcd-backup кластера принимается при полной спец-паре воркера");

            // Скалярные ключи домена обязаны быть plain-строками (arch/s3-clusters/02-keys.md §1–§2).
            var clusterPrefix = $"/s3/clusters/{worker.ClusterName}/";
            await WaitPlainScalarsAsync(fixture, clusterPrefix, ct);

            // Живой лидер EtcdNode по штатному ретраю (RetryIntervalSec=5, бюджет не менялся)
            // резолвит цель и выгружает слепок в бакет etcd-backups.
            await WaitSnapshotStatusAsync(fixture, "OK", 60, ct);

            (await panel.Services.GetRequiredService<SnapshotRefresher>().RefreshOnceAsync(ct))
                .IsSuccess.Should().BeTrue();
            store.Current!.SnapshotExport!.State.Should().Be("OK");
            store.Current!.Alerts.Should().NotContain(a => a.Kind == FailedAlert,
                "выгрузка DR-слепка восстановилась");
            store.Current!.Alerts.Should().NotContain(a => a.Kind == StaleAlert,
                "свежий слепок выгружен");
        }
        catch
        {
            fixture.MarkFailed();
            worker.PreserveOnFailure = true;
            throw;
        }
    }

    // Фикстура объявляет API как https://localhost:<port> (для панели на хосте);
    // контейнеру S3Worker нужен адрес, доступный из docker-сети. В реальном
    // контуре EtcdNode объявляет hostname своего контейнера.
    private static async Task RewriteDiscoveryUrlForWorkerAsync(
        LiveEtcdNodeFixture fixture, CancellationToken ct)
    {
        var key = $"/etcd/api/{fixture.NodeName}";
        var kv = await fixture.Gateway.GetAsync(fixture.EtcdEndpoint, key, ct);
        kv.IsSuccess.Should().BeTrue(kv.Error?.Message);
        kv.Value.Should().NotBeNull($"ключ {key} должен быть записан агентом");
        using var doc = JsonDocument.Parse(kv.Value!.Value);
        var fields = doc.RootElement.EnumerateObject().ToDictionary(
            p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
        fields["url"] = JsonDocument.Parse(
            $"\"https://host.docker.internal:{fixture.ApiPort}\"").RootElement.Clone();
        var put = await fixture.Gateway.PutAsync(
            fixture.EtcdEndpoint, key, JsonSerializer.Serialize(fields), lease: null, ct);
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }

    private static async Task WaitSnapshotStatusAsync(
        LiveEtcdNodeFixture fixture, string expectedState, int seconds, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(seconds);
        string? last = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var kv = await fixture.Gateway.GetAsync(fixture.EtcdEndpoint, SnapshotKey, ct);
            if (kv.IsSuccess && kv.Value is { } found)
            {
                last = found.Value;
                using var doc = JsonDocument.Parse(last);
                if (doc.RootElement.TryGetProperty("state", out var state)
                    && state.GetString() == expectedState)
                    return;
            }

            await Task.Delay(500, ct);
        }

        throw new TimeoutException(
            $"/etcd/snapshots did not reach {expectedState} within {seconds} s; last='{last}'; artifacts: {fixture.ArtifactsDir}");
    }

    private static async Task WaitPlainScalarsAsync(
        LiveEtcdNodeFixture fixture, string prefix, CancellationToken ct)
    {
        var keys = new[] { prefix + "endpoints", prefix + "nodes/n1/state", prefix + "nodes/n1/placed_on" };
        var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var complete = true;
            foreach (var key in keys)
            {
                var kv = await fixture.Gateway.GetAsync(fixture.EtcdEndpoint, key, ct);
                if (!kv.IsSuccess || kv.Value is null)
                {
                    complete = false;
                    break;
                }

                values[key] = kv.Value.Value;
            }

            if (complete)
            {
                if (values[prefix + "nodes/n1/state"] != "RUNNING"
                    || !values[prefix + "endpoints"].StartsWith("s3w-", StringComparison.Ordinal))
                {
                    await Task.Delay(500, ct);
                    continue;
                }

                values[prefix + "endpoints"].Should().StartWith("s3w-").And.EndWith(":9000");
                values[prefix + "endpoints"].Should().NotContain("\"");
                values[prefix + "nodes/n1/placed_on"].Should().Be("local");
                return;
            }

            await Task.Delay(500, ct);
        }

        throw new TimeoutException($"plain scalar keys under {prefix} did not appear within 60 s");
    }

    /// <summary>Собственный контейнер S3Worker на сети живого EtcdNode с
    /// динамическим host-портом; канал 3 и спец-пара инжектируются харнессом,
    /// а имя бакета задаётся ключом /settings/s3worker/bucket (как EtcdNode при
    /// создании воркера). Teardown own-only с телеметрией.</summary>
    private sealed class EtcdBackupS3WorkerHarness : IAsyncDisposable
    {
        private const string LabelKey = "datacluster.test.run";
        private const string OwnS3Image = "owns3:dev";
        private const string BucketKey = "/settings/s3worker/bucket";

        private readonly LiveEtcdNodeFixture _fixture;
        private string? _containerId;
        private bool _started;

        public string RunTag { get; } = Guid.NewGuid().ToString("N")[..8];
        public string ClusterName => "eb" + RunTag;
        public string ContainerName => $"s3worker-{RunTag}";
        public string BucketName => "s3w-it-" + RunTag[..6];
        public string TelemetryDir => $"/tmp/datacluster-etcdbackup-it-{RunTag}";
        public bool PreserveOnFailure { get; set; }
        public string Endpoint { get; private set; } = "";

        public EtcdBackupS3WorkerHarness(LiveEtcdNodeFixture fixture) => _fixture = fixture;

        public async Task StartAsync(CancellationToken ct)
        {
            var seeded = await _fixture.Gateway.PutAsync(
                _fixture.EtcdEndpoint, BucketKey, BucketName, lease: null, ct);
            seeded.IsSuccess.Should().BeTrue(seeded.Error?.Message);
            var (workerCert, workerKey) = TestPki.Issue(
                _fixture.CaPem, _fixture.CaKeyPem, "s3worker", TestPki.ClientAuth);
            var (adminCert, adminKey) = TestPki.Issue(
                _fixture.CaPem, _fixture.CaKeyPem, "adminpanel", TestPki.ClientAuth);
            _adminCert = adminCert;
            _adminKey = adminKey;

            var args = new List<string>
            {
                "run", "-d",
                "--name", ContainerName,
                "--label", $"{LabelKey}={RunTag}",
                "--label", "datacluster.managed=true",
                "--label", "datacluster.worker.type=s3worker",
                "--label", $"datacluster.worker.instance={ContainerName}",
                "--network", _fixture.NetworkName,
                "--add-host", "host.docker.internal:host-gateway",
                "-v", "/var/run/docker.sock:/var/run/docker.sock",
                "-p", "127.0.0.1::8080",
            };
            foreach (var (key, value) in Env(workerCert, workerKey))
            {
                args.Add("-e");
                args.Add($"{key}={value}");
            }

            args.Add(BranchImageTag.Image("datacluster/s3worker"));
            _containerId = (await DockerAsync(false, [.. args])).Trim();
            _containerId.Should().NotBeEmpty($"docker run for {ContainerName}");
            _started = true;

            var portRaw = await DockerAsync(false, "port", ContainerName, "8080/tcp");
            var portPart = portRaw.Trim().Split('\n')[0].Split(':')[^1];
            ushort.TryParse(portPart, out var hostPort).Should().BeTrue($"dynamic port from '{portRaw}'");
            Endpoint = $"https://localhost:{hostPort}";

            using var http = CreateAdminHttpClient();
            http.Timeout = TimeSpan.FromSeconds(2);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    using var probe = await http.GetAsync("/healthz", ct);
                    if (probe.StatusCode == HttpStatusCode.OK)
                        return;
                }
                catch (HttpRequestException)
                {
                    // воркер ещё стартует
                }

                await Task.Delay(250, ct);
            }

            throw new TimeoutException($"S3Worker {ContainerName} /healthz did not become ready within 30 s");
        }

        private string _adminCert = "";
        private string _adminKey = "";

        private IEnumerable<(string Key, string Value)> Env(string workerCert, string workerKey)
        {
            // Имена env канала 3 и спец-пары (S3WorkerEnv) заданы литералами:
            // AdminPanel.IntegrationTests не ссылается на DataCluster.S3Worker.Core.
            yield return ("S3WORKER_API__TLS__CLIENT_CERT", workerCert);
            yield return ("S3WORKER_API__TLS__CLIENT_KEY", workerKey);
            yield return ("S3WORKER_API__TLS__CLIENT_CA_PEM", _fixture.CaPem);
            yield return ("S3WORKER_API__ETCD_NODES", $"https://host.docker.internal:{_fixture.ApiPort}");
            yield return ("S3WORKER_API__INSTANCE", ContainerName);
            yield return ("S3WORKER_API__ADVERTISE_URL", $"https://{ContainerName}:8080");
            yield return ("S3W_ETCD_BACKUP_ACCESSKEY", "it-eb-access");
            yield return ("S3W_ETCD_BACKUP_SECRETKEY", "it-eb-secret");
            yield return ("S3WORKER_DOCKER__CONTOURNETWORK", _fixture.NetworkName);
            yield return ("S3WORKER_DOCKER__IMAGES__OWNS3", OwnS3Image);
            yield return ("S3WORKER_DOCKER__TESTLABELKEY", LabelKey);
            yield return ("S3WORKER_DOCKER__TESTLABELVALUE", RunTag);
            yield return ("S3WORKER_OWNS3__REPLICATIONRECONCILEINTERVALSEC", "0");
        }

        public HttpClient CreateAdminHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                SslOptions = new SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                    ClientCertificates = new X509CertificateCollection
                    {
                        X509Certificate2.CreateFromPem(_adminCert, _adminKey),
                    },
                },
            };
            return new HttpClient(handler)
            {
                BaseAddress = new Uri(Endpoint),
                Timeout = TimeSpan.FromSeconds(15),
            };
        }

        public async ValueTask DisposeAsync()
        {
            if (!_started)
                return;

            Directory.CreateDirectory(TelemetryDir);
            var filter = $"label={LabelKey}={RunTag}";
            var volumeFilter = $"label=s3worker={ClusterName}";
            var ownContainers = (await DockerAsync(true,
                ["ps", "-a", "--filter", filter, "--format", "{{.ID}} {{.Names}}"]))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var ownVolumes = (await DockerAsync(true,
                ["volume", "ls", "--filter", volumeFilter, "--format", "{{.Name}}"]))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "owned-inventory.txt"),
                $"runTag={RunTag}\ncontainers={string.Join(",", ownContainers)}\nvolumes={string.Join(",", ownVolumes)}\n");
            await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "docker-ps.txt"),
                await DockerAsync(true, "ps", "-a"));
            await File.WriteAllTextAsync(Path.Combine(TelemetryDir, "docker-volumes.txt"),
                await DockerAsync(true, "volume", "ls"));
            foreach (var line in ownContainers)
            {
                var id = line.Split(' ', 2)[0];
                var name = line.Split(' ', 2)[1];
                await File.WriteAllTextAsync(
                    Path.Combine(TelemetryDir, $"container-{name}.log"),
                    await DockerLogsCombinedAsync(id));
                await File.WriteAllTextAsync(
                    Path.Combine(TelemetryDir, $"container-{name}.inspect.json"),
                    await DockerAsync(true, "inspect", id));
            }

            foreach (var volume in ownVolumes)
                await File.WriteAllTextAsync(
                    Path.Combine(TelemetryDir, $"volume-{volume}.inspect.json"),
                    await DockerAsync(true, "volume", "inspect", volume));

            if (PreserveOnFailure)
                return;

            if (ownContainers.Length > 0)
                await DockerAsync(false, ["rm", "-f", .. ownContainers.Select(c => c.Split(' ', 2)[0])]);
            if (ownVolumes.Length > 0)
                await DockerAsync(false, ["volume", "rm", .. ownVolumes]);

            var leftContainers = (await DockerAsync(true, "ps", "-a", "--filter", filter, "--format", "{{.Names}}")).Trim();
            var leftVolumes = (await DockerAsync(true, "volume", "ls", "--filter", filter, "--format", "{{.Name}}")).Trim();
            leftContainers.Should().BeEmpty("own-only container cleanup");
            leftVolumes.Should().BeEmpty("own-only worker container cleanup");
            var leftOwnVolumes = (await DockerAsync(true, "volume", "ls",
                "--filter", volumeFilter, "--format", "{{.Name}}")).Trim();
            leftOwnVolumes.Should().BeEmpty("own-only volume cleanup");
            var deleted = await _fixture.Gateway.DeleteAsync(
                _fixture.EtcdEndpoint, BucketKey, prefix: false, CancellationToken.None);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
        }

        private static async Task<string> DockerLogsCombinedAsync(string target)
        {
            var psi = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("logs");
            psi.ArgumentList.Add("--tail");
            psi.ArgumentList.Add("20000");
            psi.ArgumentList.Add(target);
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            await process.WaitForExitAsync(CancellationToken.None);
            return (await stdout) + (await stderr);
        }

        private static async Task<string> DockerAsync(bool okWhenMissing, params string[] args)
        {
            var psi = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi)!;
            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 && !(okWhenMissing && process.ExitCode == 1))
                throw new ApplicationException($"docker {string.Join(' ', args)} exited {process.ExitCode}: {stdout}{stderr}");
            return stdout;
        }
    }
}
