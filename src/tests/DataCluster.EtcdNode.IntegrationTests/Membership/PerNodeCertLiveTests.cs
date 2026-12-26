using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Tls;

namespace DataCluster.EtcdNode.IntegrationTests.Membership;

// Интеграционная приёмка процесса L и точек A4/A5/A6 на живом лидере
// (arch/etcdnode/processes/l-etcdnode-server-cert.md, a-membership.md A4/A5/A6,
// arch/etcdnode/07-api.md §3, внешняя спеку §2.5/§3.2–§3.4): выпуск ключа серта
// managed-узла до контейнера, старт на своём серте, fail-fast без фоллбэка,
// удаление серта вместе с ключами ноды. Окружение уникально на прогон
// (RunTag/InstallationId); телеметрия (docker-логи/inspect + срезы etcd без
// секретов) снимается ДО любого удаления, в finally удаляются только свои
// контейнеры/тома/ключи.
[Collection(EtcdNodeLiveLeaderCollection.Name)]
public sealed class PerNodeCertLiveTests(EtcdNodeLiveLeaderEnvironment env)
{
    // Существующий бюджет сходимости live-leader сценариев: 3 шага × 30 с,
    // поллинг с коротким интервалом, без фиксированных слипов.
    private const int ConvergenceBudgetSec = 90;
    private const int ProbeBudgetSec = 30;
    private static readonly IPAddress Loopback = IPAddress.Parse("127.0.0.1");

    // При падении фикстура сохраняет контейнеры/тома/сеть для разбора;
    // destructive-чистка в finally выполняется только на успешном исходе.
    private bool _failed;

    [Fact]
    public async Task NodeCert_IssuedBeforeContainer_AndAppliedOnStart()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await DeclareAsync(1);

            // A5: /etcd/nodes/used/<name> пишется до выпуска серта и до создания
            // контейнера. Ловим первый момент появления контейнера и считываем
            // ключ серта именно в этот момент: серт обязан уже существовать.
            string? nodeName = null;
            string? certAtFirstContainer = null;
            await WaitUntilAsync(async () =>
            {
                var used = await OwnUsedNamesAsync(ct);
                if (used.Count == 0) return false;
                var candidate = used[0].Name;
                if (!await ContainerExistsAsync(candidate)) return false;
                var cert = await env.GetAsync(EtcdDomainKeys.NodeServerCertKey(candidate));
                nodeName = candidate;
                certAtFirstContainer = cert.Value?.Value;
                return true;
            }, ConvergenceBudgetSec, "first detection of the managed container with its node cert", ct);

            nodeName.Should().NotBeNull("live leader must create one managed container");
            certAtFirstContainer.Should().NotBeNull(
                $"key {EtcdDomainKeys.NodeServerCertKey(nodeName!)} must be written before container {nodeName} is created");
            var nodeMaterial = ApiTlsJson.ParseClient(certAtFirstContainer!);
            nodeMaterial.Should().NotBeNull("node cert key must be JSON {cert_pem,key_pem,updated_unix,updated_by}");
            using var nodeCert = X509Certificate2.CreateFromPem(nodeMaterial!.CertPem, nodeMaterial.KeyPem);
            var commonMaterial = ApiTlsJson.ParseServer(await CommonServerJsonAsync());
            commonMaterial.Should().NotBeNull("common server cert key must be valid JSON");
            using var ca = X509Certificate2.CreateFromPem(commonMaterial!.ClientCaPem!);

            // CN=<name>, EKU serverAuth, цепочка к общему client_ca_pem,
            // SAN покрывает <name>, localhost, host.docker.internal и 127.0.0.1.
            nodeCert.Subject.Should().Be($"CN={nodeName}");
            ApiTlsValidator.IsServer(
                nodeCert, ca,
                [nodeName!, "localhost", "host.docker.internal"], [Loopback],
                DateTimeOffset.UtcNow).Should().BeTrue("node cert is signed by the common client_ca_pem with exact SAN");
            nodeMaterial.UpdatedBy.Should().Be("etcdnode");
            using (var doc = JsonDocument.Parse(certAtFirstContainer!))
            {
                doc.RootElement.TryGetProperty("client_ca_pem", out _).Should().BeFalse(
                    "CA fields must not be copied into the node cert key");
                doc.RootElement.TryGetProperty("client_ca_key_pem", out _).Should().BeFalse(
                    "CA private key must not be copied into the node cert key");
            }

            // После promote агент публикует /etcd/api/<name> с отпечатком
            // применённого на Kestrel серта.
            await WaitUntilAsync(async () =>
            {
                var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                if (!members.IsSuccess) return false;
                var used = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(members.Value, used, env.InstallationId);
                if (managed.Count != 1 || managed[0].Name != nodeName || managed[0].Member.IsLearner)
                    return false;
                var api = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
                return api.Value is not null;
            }, ConvergenceBudgetSec, "managed member promote and /etcd/api/<name>", ct);

            var discovery = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
            discovery.Value.Should().NotBeNull();
            using var apiDoc = JsonDocument.Parse(discovery.Value!.Value);
            apiDoc.RootElement.TryGetProperty("cert_thumbprint", out var thumbElement).Should().BeTrue(
                "agent publishes the thumbprint of the Kestrel server cert");
            var publishedThumbprint = thumbElement.GetString();
            publishedThumbprint.Should().Be(Thumbprint(nodeMaterial.CertPem),
                "published thumbprint must match the node's own server cert");
            publishedThumbprint.Should().NotBe(Thumbprint(commonMaterial!.CertPem),
                "managed node must not start on the common server cert");
        }
        catch
        {
            _failed = true;
            env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("issued-before-container");
            }
            finally
            {
                if (!_failed)
                    await CleanupOwnContourAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task FailFast_WhenNodeCertMissing()
    {
        var ct = TestContext.Current.CancellationToken;
        string? nodeName = null;
        string? certKey = null;
        string? savedCertJson = null;
        try
        {
            await DeclareAsync(1);
            nodeName = await WaitForManagedNodeWithCertAsync(ct);
            certKey = EtcdDomainKeys.NodeServerCertKey(nodeName);
            var saved = await env.GetAsync(certKey);
            saved.IsSuccess.Should().BeTrue(saved.Error?.Message);
            savedCertJson = saved.Value?.Value;
            savedCertJson.Should().NotBeNull("node cert must exist before the fail-fast probe");

            // Удаляем ключ серта одного managed-узла и перезапускаем его
            // контейнер: при старте агент обязан прерваться без фоллбэка.
            var deleted = await env.Gateway.DeleteAsync(env.Endpoint, certKey, prefix: false, ct);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            await env.DockerCliAsync($"restart {nodeName}");

            // Хост не резолвит docker-DNS managed-узла: проба :8080/healthz
            // идёт из внешнего узла сети контура (python3 в образе, без
            // хардкод-портов хоста и без фиксированного sleep).
            var probeContainer = env.NodeName(1);
            var healthUp = false;
            await WaitUntilAsync(async () =>
            {
                var (up, _) = await ProbeHealthAsync(probeContainer, nodeName!);
                if (up) { healthUp = true; return true; }
                return false;
            }, ProbeBudgetSec, "healthz of the managed node must stay down (fail-fast)", ct);
            healthUp.Should().BeFalse(
                $"managed {nodeName} must fail fast without falling back to the common cert or env cert");

            // Телеметрия до восстановления: логи контейнера содержат причину
            // fail-fast, inspect — фактическое состояние restart-цикла.
            var logs = await DockerBestEffortAsync($"logs --tail 20000 {nodeName}");
            logs.Should().Contain("fail-fast without fallback",
                $"managed {nodeName} must log the fail-fast reason without secret values");
        }
        catch
        {
            _failed = true;
            env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("fail-fast");
                if (!_failed && nodeName is not null && certKey is not null && savedCertJson is not null)
                {
                    var cleanupCt = CancellationToken.None;
                    var restored = await env.Gateway.PutAsync(
                        env.Endpoint, certKey, savedCertJson, null, cleanupCt);
                    restored.IsSuccess.Should().BeTrue(restored.Error?.Message);
                    await env.DockerCliAsync($"restart {nodeName}");
                    await WaitUntilAsync(async () =>
                    {
                        var (up, _) = await ProbeHealthAsync(env.NodeName(1), nodeName);
                        return up;
                    }, ProbeBudgetSec, "restored managed node healthz 200", cleanupCt);
                }
            }
            finally
            {
                if (!_failed)
                    await CleanupOwnContourAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task NodeCert_DeletedWithNodeKeys_OnScaleDown()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await DeclareAsync(1);
            var nodeName = await WaitForManagedNodeWithCertAsync(ct);
            var certKey = EtcdDomainKeys.NodeServerCertKey(nodeName);
            var used = await OwnUsedNamesAsync(ct);
            var own = used.Single(u => u.Name == nodeName);

            // До снижения N: узел RUNNING (не tombstone REMOVING), серт на месте.
            var state = await env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId));
            state.Value.Should().NotBeNull($"/etcd/nodes/{own.NodeId}/state must exist");
            state.Value!.Value.Trim('"').Should().Be(ManagedNodeStates.Running);
            (await env.GetAsync(certKey)).Value.Should().NotBeNull("node cert must exist before scale-down");

            // A4/A6 (keepTombstone:false): при переборе KEY серта удаляется
            // в той же точке, что и /etcd/nodes/used/<name> и state/placed_on.
            // При tombstone REMOVING (keepTombstone:true) серт сохраняется до
            // успешного удаления — этот путь отдельно покрыт юнит-тестом 18;
            // если tombstone наблюдается в поллинге, проверяем серт в тот момент.
            await DeclareAsync(0);
            await WaitUntilAsync(async () =>
            {
                var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                if (!members.IsSuccess) return false;
                var usedNow = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(members.Value, usedNow, env.InstallationId);
                if (managed.Count != 0 || usedNow.Any(u => u.Name == nodeName)) return false;
                var cert = await env.GetAsync(certKey);
                if (cert.Value is not null) return false;
                var nodes = await ReadNodesAsync(ct);
                if (nodes.Nodes.Any(n => n.NodeId == own.NodeId)) return false;
                if (nodes.Nodes.Any(n => n.State == ManagedNodeStates.Removing))
                {
                    var duringTombstone = await env.GetAsync(certKey);
                    duringTombstone.Value.Should().NotBeNull(
                        "node cert must remain while a REMOVING tombstone exists");
                }

                return !await ContainerExistsAsync(nodeName);
            }, ConvergenceBudgetSec, "scale-down removes node keys and its server cert", ct);

            (await env.GetAsync(EtcdDomainKeys.UsedNameKey(nodeName))).Value.Should().BeNull(
                $"/etcd/nodes/used/{nodeName} must be deleted on scale-down");
            (await env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId))).Value.Should().BeNull(
                $"state of removed node {own.NodeId} must be deleted on scale-down");
            (await env.GetAsync(certKey)).Value.Should().BeNull(
                $"{certKey} must be deleted together with the node keys");
        }
        catch
        {
            _failed = true;
            env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("deleted-on-scale-down");
                if (!_failed)
                {
                    // Возвращаем исходную декларацию N=1 и ждём сходимости перед
                    // общей зачисткой контура.
                    await DeclareAsync(1);
                    await WaitForManagedNodeWithCertAsync(CancellationToken.None);
                }
            }
            finally
            {
                if (!_failed)
                    await CleanupOwnContourAsync(CancellationToken.None);
            }
        }
    }

    private async Task DeclareAsync(int nodes)
    {
        var put = await env.PutAsync(EtcdDomainKeys.ConfigKey,
            EtcdConfigJson.Serialize(nodes, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }

    private async Task<string> CommonServerJsonAsync()
    {
        var common = await env.GetAsync(EtcdDomainKeys.CertKey);
        common.IsSuccess.Should().BeTrue(common.Error?.Message);
        common.Value.Should().NotBeNull($"{EtcdDomainKeys.CertKey} must exist");
        return common.Value!.Value;
    }

    private async Task<string> WaitForManagedNodeWithCertAsync(CancellationToken ct)
    {
        string? name = null;
        await WaitUntilAsync(async () =>
        {
            var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            if (!members.IsSuccess) return false;
            var used = await OwnUsedNamesAsync(ct);
            var (managed, _) = EtcdContourMembers.Build(members.Value, used, env.InstallationId);
            if (managed.Count != 1 || managed[0].Member.IsLearner) return false;
            var candidate = managed[0];
            if (!used.Any(u => u.Name == candidate.Name && u.NodeId == candidate.NodeId
                    && u.ModRevision == candidate.CreatedRevision)) return false;
            var nodes = await ReadNodesAsync(ct);
            if (!nodes.Nodes.Any(n => n.NodeId == candidate.NodeId
                    && n.State == ManagedNodeStates.Running
                    && n.PlacedOn is { Length: > 0 })) return false;
            var cert = await env.GetAsync(EtcdDomainKeys.NodeServerCertKey(candidate.Name));
            if (cert.Value is null || !await ContainerExistsAsync(candidate.Name)) return false;
            name = candidate.Name;
            return true;
        }, ConvergenceBudgetSec, "one managed node with its server cert and RUNNING state", ct);
        return name!;
    }

    private async Task<(IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes,
        IReadOnlyList<EtcdNodesParser.UsedName> Used)> ReadNodesAsync(CancellationToken ct)
    {
        var range = await env.Gateway.RangeAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, ct);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        var kvs = range.Value ?? [];
        return (EtcdNodesParser.Parse(kvs), EtcdNodesParser.ParseUsed(kvs));
    }

    private async Task<IReadOnlyList<EtcdNodesParser.UsedName>> OwnUsedNamesAsync(CancellationToken ct)
        => (await ReadNodesAsync(ct)).Used
            .Where(u => EtcdNodeName.TryParse(u.Name, out var parts)
                        && parts.InstallationId == env.InstallationId)
            .ToList();

    private async Task<bool> ContainerExistsAsync(string name)
    {
        try
        {
            var id = (await env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {name}")).Trim();
            return id.Length > 0;
        }
        catch (ApplicationException e) when (IsMissingDockerObject(e.Message))
        {
            return false;
        }
    }

    private static bool IsMissingDockerObject(string message)
        => message.Contains("No such object", StringComparison.OrdinalIgnoreCase)
           || message.Contains("No such container", StringComparison.OrdinalIgnoreCase);

    // Проба :8080/healthz managed-узла из внешнего узла сети контура:
    // открытая TLS-грань, код 200 и тело Healthy/Degraded.
    private async Task<(bool Up, string Output)> ProbeHealthAsync(string probeContainer, string nodeName)
    {
        var script = "import ssl,urllib.request; "
            + "ctx=ssl._create_unverified_context(); "
            + $"r=urllib.request.urlopen('https://{nodeName}:8080/healthz', context=ctx, timeout=2); "
            + "print(r.status); print(r.read().decode())";
        try
        {
            var output = await env.DockerCliAsync($"exec {probeContainer} python3 -c \"{script}\"");
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return (lines.Length > 0 && lines[0] == "200"
                    && (lines.Length < 2 || lines[1] is "Healthy" or "Degraded"), output.Trim());
        }
        catch (ApplicationException e)
        {
            return (false, e.Message);
        }
    }

    private static async Task WaitUntilAsync(
        Func<Task<bool>> predicate, int budgetSec, string because, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(budgetSec);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate()) return;
            await Task.Delay(250, ct);
        }

        throw new TimeoutException($"condition was not met within {budgetSec} s: {because}");
    }

    private static string Thumbprint(string certPem)
    {
        using var cert = X509Certificate2.CreateFromPem(certPem);
        return Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();
    }

    private async Task<string> DockerBestEffortAsync(string args)
    {
        try
        {
            return await env.DockerCliAsync(args);
        }
        catch (ApplicationException)
        {
            // Телеметрия — лучшее усилие, не маскирует ассерты сценария.
            return "";
        }
    }

    // Снятие телеметрии ДО любого удаления: docker-логи и inspect всех
    // контейнеров сети прогона (включая managed) + срезы /etcd/work,
    // /etcd/nodes/ и redacted-имена ключей сертов узлов (без PEM/ключей).
    private async Task CaptureTelemetryAsync(string scenario)
    {
        // Телеметрия — лучшее усилие: отказ записи не должен прерывать finally,
        // пропускать зачистку или подменять причину падения сценария.
        try
        {
            var dir = $"/tmp/datacluster-pernode-cert-{env.RunTag}";
            Directory.CreateDirectory(dir);
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var prefix = $"{dir}/{scenario}-{stamp}";
            var containers = (await DockerBestEffortAsync(
                $"ps -a --filter network={env.NetworkName} --format \"{{{{.Names}}}}\"")).Trim();
            await File.WriteAllTextAsync(prefix + "-containers.txt", containers);
            foreach (var name in containers.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var safe = name.Replace('/', '_');
                await File.WriteAllTextAsync($"{prefix}-{safe}.log",
                    await DockerBestEffortAsync($"logs --tail 20000 {name}"));
                await File.WriteAllTextAsync($"{prefix}-{safe}.inspect.json",
                    await DockerBestEffortAsync($"inspect {name}"));
            }

            var work = await GetNoneAsync(EtcdDomainKeys.WorkKey);
            var nodes = await env.Gateway.RangeAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, CancellationToken.None);
            var certs = await env.Gateway.RangeAsync(
                env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, CancellationToken.None);
            var etcdView = $"/etcd/work={work.Value?.Value ?? "<none>"}\n"
                + $"/etcd/nodes/={FormatKv(nodes.Value)}\n"
                + $"/workers/api_tls/servers/etcdnode/={RedactCertValues(certs.Value)}";
            await File.WriteAllTextAsync(prefix + "-etcd.txt", etcdView);
        }
        catch (Exception)
        {
            // Телеметрия — лучшее усилие, teardown продолжается.
        }
    }

    private static string FormatKv(IReadOnlyList<Kv>? kvs)
        => kvs is null || kvs.Count == 0
            ? "<none>"
            : string.Join('\n', kvs.Select(kv => $"{kv.Key}={kv.Value}"));

    private static string RedactCertValues(IReadOnlyList<Kv>? kvs)
    {
        if (kvs is null || kvs.Count == 0) return "<none>";
        var lines = new List<string>(kvs.Count);
        foreach (var kv in kvs)
        {
            string? updatedBy = null;
            string? thumb = null;
            try
            {
                using var doc = JsonDocument.Parse(kv.Value);
                if (doc.RootElement.TryGetProperty("updated_by", out var by))
                    updatedBy = by.GetString();
                if (doc.RootElement.TryGetProperty("cert_pem", out var cert)
                    && cert.ValueKind == JsonValueKind.String)
                    thumb = Thumbprint(cert.GetString()!);
            }
            catch (Exception e) when (e is JsonException or CryptographicException)
            {
                // Не-JSON значение: в телеметрию попадает только имя ключа.
            }

            lines.Add($"{kv.Key} updated_by={updatedBy ?? "?"} cert_sha256={thumb ?? "?"}");
        }

        return string.Join('\n', lines);
    }

    // Own-only зачистка: снимаем декларацию (иначе лидер добавит managed-члена
    // на место удалённого), выводим свои члены из raft ДО контейнеров, удаляем
    // свои ключи ноды и серты, сносим свои контейнеры/тома и проверяем чистоту.
    private async Task CleanupOwnContourAsync(CancellationToken ct)
    {
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(ProbeBudgetSec);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var list = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            if (!list.IsSuccess) { await Task.Delay(500, ct); continue; }
            var used = await OwnUsedNamesAsync(ct);
            var (managed, _) = EtcdContourMembers.Build(list.Value, used, env.InstallationId);
            if (managed.Count == 0) break;
            foreach (var m in managed)
                await env.Gateway.MemberRemoveAsync(env.Endpoint, m.Member.Id, ct);
            await Task.Delay(500, ct);
        }

        var finalMembers = await env.Gateway.MemberListAsync(env.Endpoint, ct);
        finalMembers.IsSuccess.Should().BeTrue(finalMembers.Error?.Message);
        var (_, leftUsed) = await ReadNodesAsync(ct);
        var (leftManaged, _) = EtcdContourMembers.Build(finalMembers.Value, leftUsed, env.InstallationId);
        leftManaged.Should().BeEmpty("own managed members must leave raft before container cleanup");
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, prefix: true, ct);
        foreach (var u in leftUsed.Where(u => EtcdNodeName.TryParse(u.Name, out var p)
                                              && p.InstallationId == env.InstallationId))
            await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.NodeServerCertKey(u.Name), prefix: false, ct);
        await env.CleanupOwnManagedObjectsAsync(ct);
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.WorkKey, prefix: false, ct);

        var certs = await env.Gateway.RangeAsync(
            env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        certs.IsSuccess.Should().BeTrue(certs.Error?.Message);
        (certs.Value ?? []).Should().BeEmpty("own node server cert keys must be removed by teardown");
        var config = await GetNoneAsync(EtcdDomainKeys.ConfigKey);
        config.Value.Should().BeNull("declaration must be removed by teardown");
    }

    private async Task<Result<Kv?>> GetNoneAsync(string key)
        => await env.Gateway.GetAsync(env.Endpoint, key, CancellationToken.None);
}
