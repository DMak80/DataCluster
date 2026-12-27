using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Tls;

namespace DataCluster.EtcdNode.IntegrationTests.Membership;

// Общие примитивы live-leader сценариев процесса L: все хелперы работают
// исключительно с окружением своего тестового класса/коллекции (RunTag,
// InstallationId, сеть и контейнеры), без общего мутабельного состояния.
public abstract partial class PerNodeCertLiveTestBase(EtcdNodeLiveLeaderEnvironment env)
{
    protected EtcdNodeLiveLeaderEnvironment Env { get; } = env;

    // Существующий бюджет сходимости live-leader сценариев: 3 шага × 30 с,
    // поллинг с коротким интервалом, без фиксированных слипов.
    protected const int ConvergenceBudgetSec = 90;
    protected const int ProbeBudgetSec = 30;
    protected static readonly IPAddress Loopback = IPAddress.Parse("127.0.0.1");

    // При падении фикстура сохраняет контейнеры/тома/сеть для разбора;
    // destructive-чистка в finally выполняется только на успешном исходе.
    protected bool _failed;

    // Проба API managed-узла из внешнего узла сети контура: managed-контейнер
    // не публикует host-портов, поэтому HTTPS-запросы идут внутри docker-сети
    // через python3 (динамический порт 8080 не хардкодится на хосте).
    protected const string PythonProbeScript = """
        import hashlib, http.client, json, os, ssl, sys, tempfile

        data = json.load(sys.stdin)
        with tempfile.TemporaryDirectory() as d:
            ca_path = os.path.join(d, 'ca.pem')
            with open(ca_path, 'w') as f:
                f.write(data['ca'])
            ident_paths = {}
            for name, ident in data['identities'].items():
                cert_path = os.path.join(d, name + '.cert.pem')
                key_path = os.path.join(d, name + '.key.pem')
                with open(cert_path, 'w') as f:
                    f.write(ident['cert'])
                with open(key_path, 'w') as f:
                    f.write(ident['key'])
                ident_paths[name] = (cert_path, key_path)
            out = []
            for case in data['cases']:
                entry = {'name': case['name'], 'status': 0, 'body': '', 'thumbprint': ''}
                try:
                    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
                    ctx.check_hostname = False
                    ctx.verify_mode = ssl.CERT_REQUIRED
                    ctx.load_verify_locations(cafile=ca_path)
                    ident = case.get('identity')
                    if ident is not None:
                        cert_path, key_path = ident_paths[ident]
                        ctx.load_cert_chain(certfile=cert_path, keyfile=key_path)
                    conn = http.client.HTTPSConnection(data['target'], 8080, context=ctx, timeout=2)
                    headers = {}
                    body = case.get('body')
                    if body is not None:
                        headers['Content-Type'] = 'application/json'
                    conn.request(case['method'], case['path'], body=body, headers=headers)
                    resp = conn.getresponse()
                    entry['status'] = resp.status
                    entry['body'] = resp.read().decode('utf-8', 'replace')[:512]
                    der = conn.sock.getpeercert(binary_form=True)
                    entry['thumbprint'] = hashlib.sha256(der).hexdigest() if der else ''
                    conn.close()
                except Exception as e:
                    entry['body'] = str(e)[:512]
                out.append(entry)
            print(json.dumps(out))
        """;

    protected async Task DeclareAsync(int nodes)
    {
        var put = await Env.PutAsync(EtcdDomainKeys.ConfigKey,
            EtcdConfigJson.Serialize(nodes, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }
}

// Интеграционная приёмка процесса L и точек A4/A5/A6 на живом лидере
// (arch/etcdnode/processes/l-etcdnode-server-cert.md, a-membership.md A4/A5/A6,
// arch/etcdnode/07-api.md §1–§3, 01-agent.md §3–§4): выпуск ключа серта узла
// до контейнера, временный env-серт только для POST /api/etcd/password (403 на
// остальные запросы по клиентскому сертификату; открытые грани без серта не
// подчиняются ограничению), пароль → promote → ожидание полной готовности
// локального etcd → чтение постоянного серта → подстановка для новых соединений
// и забывание env-серта, отсутствие декларации доступности до чтения серта и
// PROVISIONING → RUNNING, fail-fast без фоллбэка, удаление серта вместе с
// ключами ноды. Окружение уникально на прогон (RunTag/InstallationId);
// телеметрия (docker-логи/inspect + срезы etcd без секретов) снимается ДО
// любого удаления, в finally удаляются только свои контейнеры/тома/ключи.
[Collection(EtcdNodeLiveLeaderCollection.Name)]
public sealed class PerNodeCertLiveTests(EtcdNodeLiveLeaderEnvironment env)
    : PerNodeCertLiveTestBase(env)
{
    [Fact]
    public async Task NodeCert_IssuedBeforeContainer_AndAppliedOnStart()
    {
        var ct = TestContext.Current.CancellationToken;
        var declaredAt = DateTimeOffset.UtcNow;
        try
        {
            await DeclareAsync(1);

            // A5: /etcd/nodes/used/<name> пишется до выпуска серта и до создания
            // контейнера. Ловим первый момент появления контейнера и считываем
            // ключ серта именно в этот момент: серт обязан уже существовать.
            string? nodeName = null;
            string? certAtFirstContainer = null;
            Dictionary<string, string>? envAtFirstContainer = null;
            await WaitUntilAsync(async () =>
            {
                var used = await OwnUsedNamesAsync(ct);
                if (used.Count == 0) return false;
                var candidate = used[0].Name;
                if (!await ContainerExistsAsync(candidate)) return false;
                var cert = await Env.GetAsync(EtcdDomainKeys.NodeServerCertKey(candidate));
                nodeName = candidate;
                certAtFirstContainer = cert.Value?.Value;
                envAtFirstContainer = await ReadContainerEnvAsync(candidate);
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

            var permanentThumbprint = Thumbprint(nodeMaterial.CertPem);
            var commonThumbprint = Thumbprint(commonMaterial.CertPem);

            // Временный серт из env (ETCDNODE_API_TLS_CERT/KEY/CLIENT_CA):
            // CN <name> = имя контейнера-ноды, EKU serverAuth, SAN только <name>,
            // notBefore=now, notAfter=now+5 мин, подпись общим корневым CA из
            // /workers/api_tls/etcdnode, без записи в etcd.
            var (tempCertPem, tempKeyPem, tempClientCaPem) = TempEnvMaterial(envAtFirstContainer!);
            AssertTempEnvCertContract(nodeName!, tempCertPem, tempKeyPem, tempClientCaPem,
                commonMaterial.ClientCaPem!, declaredAt, permanentThumbprint, commonThumbprint);
            var certs = await Env.Gateway.RangeAsync(
                Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            certs.IsSuccess.Should().BeTrue(certs.Error?.Message);
            (certs.Value ?? []).Should().ContainSingle(kv => kv.Key == EtcdDomainKeys.NodeServerCertKey(nodeName!),
                "the temporary env cert is never written to etcd");

            // До чтения постоянного серта и перехода PROVISIONING → RUNNING
            // доступность ноды не декларируется: статус, /etcd/api/<name>,
            // /etcd/instances/<name>. Единый range даёт согласованный снимок:
            // лидер может успеть promote между отдельными чтениями, поэтому
            // инвариант проверяется по одному снимку, а при уже RUNNING тест
            // переходит к ожиданию декларации с постоянным отпечатком ниже.
            var own = (await OwnUsedNamesAsync(ct)).Single(u => u.Name == nodeName);
            var snapshot = await Env.Gateway.RangeAsync(Env.Endpoint, "/etcd/", ct);
            snapshot.IsSuccess.Should().BeTrue(snapshot.Error?.Message);
            var snapshotByKey = (snapshot.Value ?? [])
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var state = snapshotByKey.GetValueOrDefault(EtcdDomainKeys.StateKey(own.NodeId))?.Trim('"');
            (state == ManagedNodeStates.Provisioning || state == ManagedNodeStates.Running)
                .Should().BeTrue("managed node state must be PROVISIONING or RUNNING at first container");
            if (state == ManagedNodeStates.Provisioning)
            {
                snapshotByKey.Should().NotContainKey($"{EtcdDomainKeys.ApiPrefix}{nodeName}",
                    "/etcd/api/<name> must not be written before the node cert is read");
                snapshotByKey.Should().NotContainKey($"{EtcdDomainKeys.InstancesPrefix}{nodeName}",
                    "/etcd/instances/<name> must not be written before the node cert is read");
            }

            // После promote и ожидания полной готовности локального etcd агент
            // читает постоянный серт, переключается на него и публикует отпечаток.
            await WaitUntilAsync(async () =>
            {
                var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
                if (!members.IsSuccess) return false;
                var used = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(members.Value, used, Env.InstallationId);
                if (managed.Count != 1 || managed[0].Name != nodeName || managed[0].Member.IsLearner)
                    return false;
                var api = await Env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
                if (api.Value is null) return false;
                using var apiDoc = JsonDocument.Parse(api.Value.Value);
                return apiDoc.RootElement.TryGetProperty("cert_thumbprint", out var thumb)
                       && thumb.GetString() == permanentThumbprint;
            }, ConvergenceBudgetSec, "managed member promote and /etcd/api/<name> with the node cert thumbprint", ct);

            var discovery = await Env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
            discovery.Value.Should().NotBeNull();
            using var apiDoc = JsonDocument.Parse(discovery.Value!.Value);
            apiDoc.RootElement.GetProperty("cert_thumbprint").GetString().Should().Be(permanentThumbprint,
                "published thumbprint must match the node's own server cert");
            apiDoc.RootElement.GetProperty("cert_thumbprint").GetString().Should().NotBe(commonThumbprint,
                "managed node must not start on the common server cert");
            apiDoc.RootElement.GetProperty("cert_thumbprint").GetString().Should().NotBe(Thumbprint(tempCertPem),
                "managed node must not start on the temporary env cert");
            (await Env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}")).Value?.Value.Trim('"')
                .Should().Be(nodeName, "instances key declares the node only after reading its permanent cert");
            // Канон (a-membership.md:144–146): лидер проверяет канонические
            // факты агента и пишет RUNNING на следующем тике после публикации
            // /etcd/api/<name> с отпечатком постоянного серта; ожидаем перехода
            // в рамках существующего ConvergenceBudgetSec, без фиксированных слипов.
            await WaitUntilAsync(async () =>
            {
                var stateKv = await Env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId));
                return stateKv.Value?.Value.Trim('"') == ManagedNodeStates.Running;
            }, ConvergenceBudgetSec, "node state reaches RUNNING after cert activation", ct);
            (await Env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId))).Value?.Value.Trim('"')
                .Should().Be(ManagedNodeStates.Running, "node reaches RUNNING after cert activation");

            // После подстановки постоянного серта 403-гейт снят, env-серт забыт:
            // другие клиентские серты с тем же корневым CA обслуживаются, новые
            // соединения получают постоянный серт узла, открытые грани работают
            // без клиентского серта.
            var (otherClientCert, otherClientKey) =
                Api.TestPki.IssueCertificate(Env.ApiCaPem, Env.ApiCaKeyPem, "etcdnode");
            var results = await ProbeManagedApiAsync(Env.NodeName(1), nodeName!,
            [
                new("healthz-open", "GET", "/healthz", null),
                new("metrics-open", "GET", "/metrics", null),
                new("discovery-open", "GET", "/api/discovery/nodes", null),
                new("config-other-ca", "GET", "/api/etcd/config", "other"),
            ],
            new Dictionary<string, (string CertPem, string KeyPem)>
            {
                ["other"] = (otherClientCert, otherClientKey),
            }, ct);
            results["healthz-open"].Status.Should().Be(200, "/healthz is open without a client certificate");
            results["healthz-open"].Thumbprint.Should().Be(permanentThumbprint,
                "new connections receive the node's permanent server cert");
            results["healthz-open"].Thumbprint.Should().NotBe(Thumbprint(tempCertPem),
                "the temporary env cert is forgotten after substitution");
            results["metrics-open"].Status.Should().Be(200, "/metrics is an open edge");
            results["discovery-open"].Status.Should().Be(200, "GET /api/discovery/nodes is an open edge");
            results["config-other-ca"].Status.Should().Be(200,
                "after substitution cert-protected requests are served for other client certs with the same CA");
        }
        catch
        {
            _failed = true;
            Env.MarkFailed();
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
            var saved = await Env.GetAsync(certKey);
            saved.IsSuccess.Should().BeTrue(saved.Error?.Message);
            savedCertJson = saved.Value?.Value;
            savedCertJson.Should().NotBeNull("node cert must exist before the fail-fast probe");
            var own = (await OwnUsedNamesAsync(ct)).Single(u => u.Name == nodeName);
            var savedMaterial = ApiTlsJson.ParseClient(savedCertJson!);
            savedMaterial.Should().NotBeNull("saved node cert key must be valid JSON");

            // Переводим узел в PROVISIONING и удаляем ключ постоянного серта,
            // затем перезапускаем контейнер: агент стартует на временном env-серте,
            // но не может прочитать постоянный серт и не декларирует доступность.
            var provisioning = await Env.PutAsync(
                EtcdDomainKeys.StateKey(own.NodeId), $"\"{ManagedNodeStates.Provisioning}\"");
            provisioning.IsSuccess.Should().BeTrue(provisioning.Error?.Message);
            var deleted = await Env.Gateway.DeleteAsync(Env.Endpoint, certKey, prefix: false, ct);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            var logsBeforeRestart = await DockerBestEffortAsync($"logs --tail 20000 {nodeName}");
            await Env.DockerCliAsync($"restart {nodeName}");

            var containerEnv = await ReadContainerEnvAsync(nodeName);
            var (tempCertPem, tempKeyPem, tempClientCaPem) = TempEnvMaterial(containerEnv);
            var commonMaterial = ApiTlsJson.ParseServer(await CommonServerJsonAsync());
            commonMaterial.Should().NotBeNull("common server cert key must be valid JSON");
            var tempThumbprint = Thumbprint(tempCertPem);
            var commonThumbprint = Thumbprint(commonMaterial!.CertPem);
            AssertTempEnvCertContract(nodeName, tempCertPem, tempKeyPem, tempClientCaPem,
                commonMaterial.ClientCaPem!, null, Thumbprint(savedMaterial!.CertPem), commonThumbprint);

            // /healthz без сертификата работает и служит проверкой готовности
            // узла принимать запросы с новым сертом, а НЕ признаком доступности
            // ноды по постоянному серту.
            string healthThumbprint = "";
            await WaitUntilAsync(async () =>
            {
                var (up, _, thumbprint) = await ProbeHealthAsync(Env.NodeName(1), nodeName!);
                if (up) healthThumbprint = thumbprint;
                return up;
            }, ProbeBudgetSec, "healthz of the managed node on the temporary env cert", ct);
            healthThumbprint.Should().Be(tempThumbprint,
                "readiness probe /healthz is served by the temporary env cert, with no fallback to the common cert");
            healthThumbprint.Should().NotBe(commonThumbprint,
                "managed node must not fall back to /workers/api_tls/etcdnode");

            // Fail-fast (§3.3): при отсутствии ключа постоянного серта агент
            // прекращает старт без фоллбэка, не переходит на постоянный/общий
            // серт и не поднимает циклы. Разграничение 403/открытые грани на
            // временном серте покрыто юнит-тестом 19, в живом тесте не гоняем
            // батч запросов параллельно с shutdown.
            string failFastLogs = "";
            await WaitUntilAsync(async () =>
            {
                var logs = await DockerBestEffortAsync($"logs --tail 20000 {nodeName}");
                failFastLogs = logs.Length > logsBeforeRestart.Length
                    ? logs[logsBeforeRestart.Length..]
                    : logs;
                return failFastLogs.Contains("fail-fast without fallback: status Missing", StringComparison.Ordinal);
            }, ProbeBudgetSec, "fail-fast without fallback: status Missing in managed agent logs", ct);
            failFastLogs.Should().Contain("fail-fast without fallback: status Missing",
                "managed agent must fail fast when its permanent cert key is missing");
            failFastLogs.Should().NotContain("source etcd:",
                "managed node must not activate a permanent cert while its key is missing");
            failFastLogs.Should().NotContain("keepalive loop started",
                "managed node must not start loops after fail-fast");

            // До чтения постоянного серта доступность ноды не декларируется:
            // lease-ключи /etcd/api/<name> и /etcd/instances/<name> отсутствуют
            // (протухают ≤15 с после рестарта). State может быть RUNNING: для
            // уже promoted (voting) члена это факт лидера, а не декларация агента.
            await WaitUntilAsync(async () =>
            {
                var api = await Env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
                var instance = await Env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}");
                return api.Value is null && instance.Value is null;
            }, ProbeBudgetSec, "no availability declaration while the permanent cert is missing", ct);
            (await Env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}")).Value.Should().BeNull(
                "/etcd/api/<name> must not be written without the node cert");
            (await Env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}")).Value.Should().BeNull(
                "/etcd/instances/<name> must not be written without the node cert");

            // Телеметрия до восстановления: docker-логи и inspect содержат
            // причину работы на временном серте без подмены постоянным/общим.
            // Проверяем только строки ПОСЛЕ рестарта (до рестарта узел работал
            // на постоянном серте, и его строки остались в журнале контейнера).
            var logs = await DockerBestEffortAsync($"logs --tail 20000 {nodeName}");
            var afterRestart = logs.Length > logsBeforeRestart.Length
                ? logs[logsBeforeRestart.Length..]
                : logs;
            afterRestart.Should().Contain("source env",
                $"managed {nodeName} must log the temporary env cert source after restart without secret values");
            afterRestart.Should().NotContain("source etcd:",
                $"managed {nodeName} must not activate a permanent cert while its key is missing");
        }
        catch
        {
            _failed = true;
            Env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("fail-fast");
                // Восстановление ключа выполняется независимо от _failed: падение
                // сценария не должно заражать следующие тесты в общей коллекции.
                if (nodeName is not null && certKey is not null && savedCertJson is not null)
                {
                    var cleanupCt = CancellationToken.None;
                    var restored = await Env.Gateway.PutAsync(
                        Env.Endpoint, certKey, savedCertJson, null, cleanupCt);
                    restored.IsSuccess.Should().BeTrue(restored.Error?.Message);
                    await Env.DockerCliAsync($"restart {nodeName}");
                    await WaitUntilAsync(async () =>
                    {
                        var (up, _, _) = await ProbeHealthAsync(Env.NodeName(1), nodeName);
                        return up;
                    }, ProbeBudgetSec, "restored managed node healthz 200", cleanupCt);
                    var restoredName = await WaitForManagedNodeWithCertAsync(cleanupCt);
                    restoredName.Should().Be(nodeName, "restored managed node must be declared again");
                    var api = await Env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
                    api.Value.Should().NotBeNull("declaration with the node cert thumbprint must be restored");
                    using var apiDoc = JsonDocument.Parse(api.Value!.Value);
                    apiDoc.RootElement.GetProperty("cert_thumbprint").GetString()
                        .Should().Be(Thumbprint(ApiTlsJson.ParseClient(savedCertJson)!.CertPem),
                            "restored declaration must carry the node's own cert thumbprint");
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
            var state = await Env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId));
            state.Value.Should().NotBeNull($"/etcd/nodes/{own.NodeId}/state must exist");
            state.Value!.Value.Trim('"').Should().Be(ManagedNodeStates.Running);
            (await Env.GetAsync(certKey)).Value.Should().NotBeNull("node cert must exist before scale-down");

            // A4/A6 (keepTombstone:false): при переборе KEY серта удаляется
            // в той же точке, что и /etcd/nodes/used/<name> и state/placed_on.
            // При tombstone REMOVING (keepTombstone:true) серт сохраняется до
            // успешного удаления — этот путь отдельно покрыт юнит-тестом 18;
            // если tombstone наблюдается в поллинге, проверяем серт в тот момент.
            await DeclareAsync(0);
            await WaitUntilAsync(async () =>
            {
                var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
                if (!members.IsSuccess) return false;
                var usedNow = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(members.Value, usedNow, Env.InstallationId);
                if (managed.Count != 0 || usedNow.Any(u => u.Name == nodeName)) return false;
                var cert = await Env.GetAsync(certKey);
                if (cert.Value is not null) return false;
                var nodes = await ReadNodesAsync(ct);
                if (nodes.Nodes.Any(n => n.NodeId == own.NodeId)) return false;
                if (nodes.Nodes.Any(n => n.State == ManagedNodeStates.Removing))
                {
                    var duringTombstone = await Env.GetAsync(certKey);
                    duringTombstone.Value.Should().NotBeNull(
                        "node cert must remain while a REMOVING tombstone exists");
                }

                return !await ContainerExistsAsync(nodeName);
            }, ConvergenceBudgetSec, "scale-down removes node keys and its server cert", ct);

            (await Env.GetAsync(EtcdDomainKeys.UsedNameKey(nodeName))).Value.Should().BeNull(
                $"/etcd/nodes/used/{nodeName} must be deleted on scale-down");
            (await Env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId))).Value.Should().BeNull(
                $"state of removed node {own.NodeId} must be deleted on scale-down");
            (await Env.GetAsync(certKey)).Value.Should().BeNull(
                $"{certKey} must be deleted together with the node keys");
        }
        catch
        {
            _failed = true;
            Env.MarkFailed();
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
}

[CollectionDefinition(PerNodeCertStrictlyOneAtATimeCollection.Name, DisableParallelization = true)]
public sealed class PerNodeCertStrictlyOneAtATimeCollection : ICollectionFixture<EtcdNodeLiveLeaderEnvironment>
{
    public const string Name = "pernode-cert-rotation-one-at-a-time";
}

[Collection(PerNodeCertStrictlyOneAtATimeCollection.Name)]
public sealed class PerNodeCertRotationOneAtATimeTests(EtcdNodeLiveLeaderEnvironment env)
    : PerNodeCertLiveTestBase(env)
{
    // Ротация (spec.md §4.2, §4.3; arch/etcdnode/08-operability.md §1): при двух
    // кандидатах на расхождение серта замена идёт строго по одному узлу; второй
    // из пары не трогается до выполнения всех 5 условий восстановления первого.
    [Fact]
    public async Task Rotation_ReplacesStrictlyOneNodeAtATime_UntilFullRecovery()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            await DeclareAsync(3);
            var initial = await WaitForConvergedManagedAsync(3,
                "3 managed nodes RUNNING with matching cert thumbprints", ct);
            var initialNames = initial.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

            var status = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
            status.IsSuccess.Should().BeTrue(status.Error?.Message);
            status.Value.LeaderMemberId.Should().NotBeNull("etcd leader must be known");
            var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
            members.IsSuccess.Should().BeTrue(members.Error?.Message);
            var leaderId = status.Value.LeaderMemberId!.Value;

            // ReplaceNamedAsync отказывает etcd-лидеру; пару берём из не-лидеров
            // в порядке CreatedRevision: первый по порядку и станет первым кандидатом.
            var nonLeaders = initial
                .Where(f => members.Value.Single(m => m.Id == f.MemberId).Id != leaderId)
                .OrderBy(f => f.ModRevision).ThenBy(f => f.Name, StringComparer.Ordinal)
                .ToList();
            nonLeaders.Count.Should().BeGreaterThanOrEqualTo(2,
                "at least two non-leader managed nodes are required for sequential rotation");
            var first = nonLeaders[0];
            var second = nonLeaders[1];

            // Имитация CERT_MISMATCH: перезаписываем персональные ключи сертов
            // обоих узлов свежими валидными сертами на те же имена; отпечаток
            // /etcd/api/<name> остаётся прежним, рантайм агентов не меняется.
            var firstCertJson = await InjectCertMismatchAsync(first.Name, ct);
            first = first with { CertJson = firstCertJson };
            var secondCertJson = await InjectCertMismatchAsync(second.Name, ct);
            var secondFacts = initial.Single(f => f.Name == second.Name) with { CertJson = secondCertJson };
            firstCertJson.Should().NotBe(initial.Single(f => f.Name == first.Name).CertJson,
                "first node's personal cert key must be overwritten with a fresh valid cert");
            secondFacts.CertJson.Should().NotBe(initial.Single(f => f.Name == second.Name).CertJson,
                "second node's personal cert key must be overwritten with a fresh valid cert");

            // Поллинг ≤90 с: фиксируем начало ровно одной замены (tombstone REMOVING
            // первого или появление нового used-имени), проверяя на каждом шаге,
            // что второй узел не затронут.
            await WaitUntilAsync(async () =>
            {
                var restoredSecond = await RestoreMismatchIfSelfHealedAsync(
                    secondFacts, [first.Name], ct);
                if (restoredSecond is { } s)
                {
                    secondFacts = s.Facts;
                    secondCertJson = s.Facts.CertJson;
                }

                await RestoreMismatchIfSelfHealedAsync(first, [secondFacts.Name], ct);
                if (!await NodeUnchangedAsync(secondFacts, ct)) return false;
                var (nodes, used) = await ReadNodesAsync(ct);
                var memberIds = (await Env.Gateway.MemberListAsync(Env.Endpoint, ct)).Value?
                    .Select(m => m.Id.ToString("x16", CultureInfo.InvariantCulture))
                    .ToHashSet(StringComparer.Ordinal) ?? [];
                var removing = nodes.Where(n => n.State == ManagedNodeStates.Removing
                    && !memberIds.Contains(n.NodeId)).ToList();
                var fresh = used.Where(u => !initialNames.Contains(u.Name)).ToList();
                removing.Count.Should().BeLessThanOrEqualTo(1, "only one replacement may start at a time");
                fresh.Count.Should().BeLessThanOrEqualTo(1, "only one replacement may start at a time");
                return removing.Count == 1 || fresh.Count == 1;
            }, ConvergenceBudgetSec, "start of exactly one replacement among the two mismatched nodes", ct);
            (await NodeUnchangedAsync(secondFacts, ct)).Should().BeTrue(
                "second node must stay unchanged when the first replacement starts");

            // Ожидаем все 5 условий полного восстановления первого узла по фактам
            // именно первого узла (spec.md §4.2, 08-operability.md §1:81–93): после
            // восстановления лидер вправе немедленно начать замену второго, поэтому
            // managed.Count == 3 и RUNNING у второго здесь НЕ требуются. Пока пять
            // условий не выполнены, ассерт неизменности второго сохраняется в силе.
            ReplacementRecovery? recovery = null;
            string? firstReplacementName = null;
            await WaitUntilAsync(async () =>
            {
                var restoredSecond = await RestoreMismatchIfSelfHealedAsync(
                    secondFacts, [first.Name], ct);
                if (restoredSecond is { } s)
                {
                    secondFacts = s.Facts;
                    secondCertJson = s.Facts.CertJson;
                }

                recovery = await ReadReplacementRecoveryAsync(
                    initialNames, [first], 3, firstReplacementName, ct);
                firstReplacementName = recovery.NewName;
                var recovered = recovery.Recovered;
                // Пока не выполнены все 5 условий первого, второй обязан быть
                // неизменным; после выполнения лидер вправе начать его замену.
                if (!recovered && !await NodeUnchangedAsync(secondFacts, ct))
                    return false;
                return recovered;
            }, ConvergenceBudgetSec, "all five recovery conditions of the first replacement", ct);

            recovery!.StateRunning.Should().BeTrue("(1) new member is promoted and RUNNING");
            recovery.HealthOk.Should().BeTrue("(2) /healthz of the new node returns 200");
            recovery.ThumbprintOk.Should().BeTrue("(3) /etcd/api/<new> matches the new node cert key thumbprint");
            recovery.QuorumOk.Should().BeTrue("(4) etcd leader is known and quorum/composition are healthy");
            recovery.OldRemoved.Should().BeTrue("(5) old container, volumes, node keys and cert are deleted");
            recovery.NewName.Should().NotBe(first.Name, "the first mismatched node must be replaced by a fresh name");

            // Только после полного восстановления первого — замена второго и
            // полная сходимость 3/3 на индивидуальных сертах.
            var final = await WaitForConvergedManagedAsync(3,
                "second replacement and full convergence of 3/3 managed nodes", ct);
            final.Should().NotContain(f => f.Name == first.Name || f.Name == second.Name
                || f.Name == secondFacts.Name,
                "both mismatched nodes must be fully replaced before convergence");
        }
        catch
        {
            _failed = true;
            Env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("rotation-one-at-a-time");
            }
            finally
            {
                if (!_failed)
                    await CleanupOwnContourAsync(CancellationToken.None);
            }
        }
    }
}

[CollectionDefinition(PerNodeCertAfterCompositionCollection.Name, DisableParallelization = true)]
public sealed class PerNodeCertAfterCompositionCollection : ICollectionFixture<EtcdNodeLiveLeaderEnvironment>
{
    public const string Name = "pernode-cert-rotation-after-composition";
}

[Collection(PerNodeCertAfterCompositionCollection.Name)]
public sealed class PerNodeCertRotationAfterCompositionTests(EtcdNodeLiveLeaderEnvironment env)
    : PerNodeCertLiveTestBase(env)
{
    // Приоритет (2) важнее начала новой ротации (3): при наличии кандидата
    // операция состава (PUT /api/etcd/config: 3→4, затем 4→3) выполняется раньше
    // cert-rotation/start; начатая затем замена кандидата доводится до конца.
    [Fact]
    public async Task Rotation_WaitsForCompositionOperations_BeforeStartingNewCandidate()
    {
        var ct = TestContext.Current.CancellationToken;
        using var sampler = new WorkTrailSampler(Env);
        try
        {
            await DeclareAsync(3);
            var initial = await WaitForConvergedManagedAsync(3,
                "3 managed nodes RUNNING with matching cert thumbprints", ct);
            var initialNames = initial.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

            var status = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
            status.IsSuccess.Should().BeTrue(status.Error?.Message);
            status.Value.LeaderMemberId.Should().NotBeNull("etcd leader must be known");
            var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
            members.IsSuccess.Should().BeTrue(members.Error?.Message);
            var leaderId = status.Value.LeaderMemberId!.Value;

            // Кандидат — первый не-лидер по возрастанию CreatedRevision
            // (spec.md §4.1, NodeCertRotationProcess.SelectCandidates). При замене
            // кандидата посторонней ротацией расхождение повторно инъецируется на
            // следующем активном не-лидере в том же порядке.
            var candidateFacts = initial
                .Where(f => members.Value.Single(m => m.Id == f.MemberId).Id != leaderId)
                .OrderBy(f => f.ModRevision).ThenBy(f => f.Name, StringComparer.Ordinal)
                .First();
            var candidateCertJson = await InjectCertMismatchAsync(candidateFacts.Name, ct);
            candidateFacts = candidateFacts with { CertJson = candidateCertJson };
            candidateFacts.CertJson.Should().NotBe(initial.Single(f => f.Name == candidateFacts.Name).CertJson,
                "candidate's personal cert key must be overwritten to create CERT_MISMATCH");
            var injectedNames = new HashSet<string>(StringComparer.Ordinal) { candidateFacts.Name };
            var injectedFacts = new List<LiveNodeFact> { candidateFacts };

            var trail = new List<WorkPhase>();
            await sampler.InitializeAsync(ct);
            await PutConfigViaApiAsync(4, ct);
            string? fourthName = null;
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                if (await RestoreMismatchIfSelfHealedAsync(candidateFacts, [], ct) is { } r)
                {
                    candidateFacts = r.Facts;
                    candidateCertJson = r.Facts.CertJson;
                    injectedNames.Add(candidateFacts.Name);
                    injectedFacts.Add(candidateFacts);
                }

                if (!await NodeUnchangedAsync(candidateFacts, ct)) return false;
                var membersNow = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
                if (!membersNow.IsSuccess) return false;
                var usedNow = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(membersNow.Value, usedNow, Env.InstallationId);
                var nodesNow = await ReadNodesAsync(ct);
                var config = EtcdConfigJson.Parse((await Env.GetAsync(EtcdDomainKeys.ConfigKey)).Value?.Value ?? "");
                if (config?.Nodes == 4 && managed.Count == 4 && nodesNow.Nodes.Count == 4
                    && nodesNow.Nodes.All(n => n.State == ManagedNodeStates.Running)
                    && managed.All(m => !m.Member.IsLearner))
                {
                    fourthName = managed.Select(m => m.Name).Single(n => !initialNames.Contains(n));
                    return true;
                }

                return false;
            }, ConvergenceBudgetSec, "composition 3→4 adds the fourth managed node before rotation", ct);
            fourthName.Should().NotBeNull("the fourth managed node must be added");
            var fourthFacts = await ReadNodeFactAsync(fourthName!, ct);
            Thumbprint(ApiTlsJson.ParseWorkerServer(fourthFacts.CertJson)!.CertPem)
                .Should().Be(fourthFacts.RuntimeThumbprint, "the fourth node must start on its own server cert");
            trail.Should().NotContain(w => w.Op == "cert-rotation" && w.Phase == "start",
                "rotation must not start during the 3→4 composition operation");

            // Операция состава 4→3 через API; фиксируем ModRevision декларации,
            // чтобы доказать порядок фаз в /etcd/work.
            var put3 = await PutConfigViaApiAsync(3, ct);
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                if (await RestoreMismatchIfSelfHealedAsync(candidateFacts, [], ct) is { } r)
                {
                    candidateFacts = r.Facts;
                    candidateCertJson = r.Facts.CertJson;
                    injectedNames.Add(candidateFacts.Name);
                    injectedFacts.Add(candidateFacts);
                }

                var membersNow = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
                if (!membersNow.IsSuccess) return false;
                var usedNow = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(membersNow.Value, usedNow, Env.InstallationId);
                var nodesNow = await ReadNodesAsync(ct);
                var config = EtcdConfigJson.Parse((await Env.GetAsync(EtcdDomainKeys.ConfigKey)).Value?.Value ?? "");
                var compositionDone = config?.Nodes == 3
                    && managed.Count == 3
                    && usedNow.All(u => u.Name != fourthName)
                    && nodesNow.Nodes.All(n => n.State == ManagedNodeStates.Running);
                // Ротация может стартовать в том же тике, что и завершение состава:
                // tombstone REMOVING или cert-rotation/start в /etcd/work означают,
                // что приоритет (2) уже выполнен и идёт замена кандидата.
                var rotationStarted = trail.Any(w => w.Op == "cert-rotation" && w.Phase == "start")
                    || nodesNow.Nodes.Any(n => n.State == ManagedNodeStates.Removing);
                if (!compositionDone && !rotationStarted
                    && !await NodeUnchangedAsync(candidateFacts, ct))
                    return false;

                return compositionDone || rotationStarted;
            }, ConvergenceBudgetSec, "composition 4→3 removes the fourth managed node before rotation", ct);
            trail.Should().NotContain(w => w.Op == "cert-rotation" && w.Phase == "start"
                && w.ModRevision <= put3.ConfigModRevision,
                "no rotation may start before the 4→3 composition declaration is applied");

            if (!trail.Any(w => w.Op == "cert-rotation" && w.Phase == "start"))
            {
                await WaitUntilAsync(async () =>
                {
                    await sampler.RecordAsync(trail, ct);
                    if (await RestoreMismatchIfSelfHealedAsync(candidateFacts, [], ct) is { } r)
                    {
                        candidateFacts = r.Facts;
                        candidateCertJson = r.Facts.CertJson;
                        injectedNames.Add(candidateFacts.Name);
                        injectedFacts.Add(candidateFacts);
                    }

                    return trail.Any(w => w.Op == "cert-rotation" && w.Phase == "start");
                }, ConvergenceBudgetSec, "cert-rotation/start after composition", ct);
            }

            var rotationStart = trail.First(w => w.Op == "cert-rotation" && w.Phase == "start");
            rotationStart.ModRevision.Should().BeGreaterThan(put3.ConfigModRevision,
                "composition 4→3 must be written to /etcd/config before rotation starts");
            rotationStart.LastError.Should().Be("cert-thumbprint-mismatch",
                "rotation must start for the injected certificate mismatch without secret values");
            var compositionBefore = trail.Where(w => w.Op == "membership"
                && w.ModRevision > put3.ConfigModRevision
                && w.ModRevision < rotationStart.ModRevision).ToList();
            compositionBefore.Should().NotBeEmpty(
                "/etcd/work must record composition phases between the 4→3 declaration and cert-rotation/start");

            // Начатая замена не прерывается: ждём полной сходимости 3/3 без
            // повторного старта ротации и продолжаем сэмплировать /etcd/work.
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                var membersNow = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
                if (!membersNow.IsSuccess) return false;
                var usedNow = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(membersNow.Value, usedNow, Env.InstallationId);
                var nodesNow = await ReadNodesAsync(ct);
                var config = EtcdConfigJson.Parse((await Env.GetAsync(EtcdDomainKeys.ConfigKey)).Value?.Value ?? "");
                if (config?.Nodes != 3 || managed.Count != 3 || usedNow.Count != 3 || nodesNow.Nodes.Count != 3)
                    return false;
                if (managed.Any(m => m.Member.IsLearner)
                    || nodesNow.Nodes.Any(n => n.State != ManagedNodeStates.Running))
                    return false;
                var certs = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
                if ((certs.Value ?? []).Count != 3) return false;
                var certByKey = (certs.Value ?? []).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                foreach (var m in managed)
                {
                    var material = ApiTlsJson.ParseWorkerServer(
                        certByKey.GetValueOrDefault(EtcdDomainKeys.NodeServerCertKey(m.Name)) ?? "");
                    if (material is null) return false;
                    var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + m.Name);
                    if (api.Value is null) return false;
                    using var doc = JsonDocument.Parse(api.Value.Value);
                    var thumb = doc.RootElement.TryGetProperty("cert_thumbprint", out var t) ? t.GetString() : null;
                    if (thumb != Thumbprint(material.CertPem)) return false;
                    if (await ContainerIdAsync(m.Name) is null) return false;
                    var (up, _, _) = await ProbeHealthAsync(Env.NodeName(1), m.Name);
                    if (!up) return false;
                }

                return true;
            }, ConvergenceBudgetSec, "candidate rotation finishes with 3/3 converged and healthy", ct);

            // Завершение ротации кандидата проверяется по каноническим фактам
            // etcd/Docker (все 5 условий восстановления нового узла, spec.md §4.2,
            // arch/etcdnode/08-operability.md §1:81–93), а не по конкретной фазе
            // cert-rotation/done в /etcd/work: после A6 cleanup-orphans tombstone
            // удалён и production-процесс не пишет done. Используется общий с
            // первым сценарием хелпер 5 условий, без дублирования логики.
            string? candidateReplacementName = null;
            ReplacementRecovery? recovery = null;
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                recovery = await ReadReplacementRecoveryAsync(
                    initialNames, injectedFacts, 3, candidateReplacementName, ct);
                candidateReplacementName = recovery.NewName;
                return recovery.Recovered;
            }, ConvergenceBudgetSec,
                "all five canonical recovery conditions of the candidate replacement", ct);

            recovery!.StateRunning.Should().BeTrue("(1) new candidate replacement is promoted and RUNNING");
            recovery.HealthOk.Should().BeTrue("(2) /healthz of the new candidate replacement returns 200");
            recovery.ThumbprintOk.Should().BeTrue(
                "(3) /etcd/api/<new> matches the new node cert key thumbprint");
            recovery.QuorumOk.Should().BeTrue("(4) etcd leader is known and quorum/composition are healthy (3/3)");
            recovery.OldRemoved.Should().BeTrue(
                "(5) old container, volumes, node keys and cert are removed");
            recovery.NewName.Should().NotBeNullOrEmpty("the candidate must be replaced by a fresh name");
            injectedNames.Should().NotContain(recovery.NewName!,
                "the candidate replacement must not reuse an injected old name");
            var remainingNodes = await ReadNodesAsync(ct);
            remainingNodes.Nodes.Should().HaveCount(3).And.OnlyContain(
                n => n.State == ManagedNodeStates.Running,
                "no REMOVING tombstone or orphan state keys may remain");
            (await OwnUsedNamesAsync(ct)).Should().HaveCount(3,
                "no orphan used-name keys may remain");
            (await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct))
                .Value.Should().HaveCount(3, "no orphan node server cert keys may remain");

            trail.Count(w => w.Op == "cert-rotation" && w.Phase == "start").Should().Be(1,
                "the started replacement must not be interrupted or restarted");
            trail.Should().Contain(w => w.Op == "membership" && w.Phase == "replacing"
                && w.ModRevision > rotationStart.ModRevision,
                "the started replacement must pass through membership/replacing");
            trail.Should().Contain(w => w.Op == "membership" && w.Phase == "cleanup-orphans"
                && w.ModRevision > rotationStart.ModRevision,
                "the started replacement must be driven to membership/cleanup-orphans");
            var final = await WaitForConvergedManagedAsync(3, "3/3 managed nodes after rotation", ct);
            final.Should().NotContain(f => injectedNames.Contains(f.Name),
                "every mismatched candidate must be replaced");
        }
        catch
        {
            _failed = true;
            Env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("rotation-after-composition");
            }
            finally
            {
                if (!_failed)
                    await CleanupOwnContourAsync(CancellationToken.None);
            }
        }
    }
}

[CollectionDefinition(PerNodeCertLeaderTransferCollection.Name, DisableParallelization = true)]
public sealed class PerNodeCertLeaderTransferCollection : ICollectionFixture<EtcdNodeLiveLeaderEnvironment>
{
    public const string Name = "pernode-cert-rotation-leader-transfer";
}

// Ротация трёх managed-узлов в состоянии CERT_MISMATCH при удалении всех
// персональных ключей серта (arch/etcdnode/processes/l-etcdnode-server-cert.md §2, §4,
// spec.md §4.1–§4.2, a-membership.md A2/A3/A4, plan.md:110): исходные факты для
// cert-error и R8, передача лидерства от внешнего лидера к managed, подтверждение
// move-leader до замены, три последовательные замены с 5 условиями полного
// восстановления после каждой, 3/3 applied и 0 осиротевших сертов.
[Collection(PerNodeCertLeaderTransferCollection.Name)]
public sealed class PerNodeCertLeaderTransferTests(EtcdNodeLiveLeaderEnvironment env)
    : PerNodeCertLiveTestBase(env)
{
    [Fact]
    public async Task Rotation_MissingAllThreeNodeCertKeys_ReplacesOneAtATime_UntilFullRecovery()
    {
        var ct = TestContext.Current.CancellationToken;
        using var sampler = new WorkTrailSampler(Env);
        var trail = new List<WorkPhase>();
        try
        {
            await DeclareAsync(3);
            var initial = await WaitForConvergedManagedAsync(3,
                "3 managed nodes RUNNING with matching cert thumbprints", ct);
            var initialNames = initial.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            var ordered = initial
                .OrderBy(f => f.ModRevision).ThenBy(f => f.Name, StringComparer.Ordinal)
                .ToList();

            var status = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
            status.IsSuccess.Should().BeTrue(status.Error?.Message);
            status.Value.LeaderMemberId.Should().NotBeNull("etcd leader must be known");
            var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
            members.IsSuccess.Should().BeTrue(members.Error?.Message);
            var leader = members.Value.Single(m => m.Id == status.Value.LeaderMemberId!.Value);
            var leaderName = leader.Name!;
            var externalNames = new[] { Env.NodeName(1), Env.NodeName(2), Env.NodeName(3) }
                .ToHashSet(StringComparer.Ordinal);
            externalNames.Should().Contain(leaderName,
                "initially the etcd leader and /etcd/leader claim holder is one of the external agents");

            // Передача лидерства от внешнего лидера к самому старому managed-узлу
            // (минимальный CreatedRevision): после исправления регистрации его
            // ReconcileLoop и SnapshotLoop стартуют и захватывают /etcd/leader.
            var moveToManaged = await Env.Gateway.MoveLeaderAsync(
                Env.EndpointOf(leaderName), ordered[0].MemberId, ct);
            moveToManaged.IsSuccess.Should().BeTrue(moveToManaged.Error?.Message);
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                var s = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
                var claim = await GetNoneAsync(EtcdDomainKeys.LeaderKey);
                return s.IsSuccess && s.Value.LeaderMemberId == ordered[0].MemberId
                    && claim.Value?.Value?.Contains(
                        $"\"instance\":\"{ordered[0].Name}\"", StringComparison.Ordinal) == true;
            }, ConvergenceBudgetSec, "etcd leader and /etcd/leader claim on the oldest managed node", ct);
            // Ассерт работы ReconcileLoop и SnapshotLoop на managed: в логах
            // managed-лидера идут тики кворум-гейта/состава и снятие слепка.
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                var logs = await DockerBestEffortAsync($"logs --tail 5000 {ordered[0].Name}");
                return logs.Contains("/v3/maintenance/status", StringComparison.Ordinal)
                    && logs.Contains("/v3/cluster/member/list", StringComparison.Ordinal)
                    && logs.Contains("etcd snapshot taken:", StringComparison.Ordinal);
            }, ProbeBudgetSec, "ReconcileLoop and SnapshotLoop ticks on the managed leader", ct);

            await sampler.InitializeAsync(ct);
            await sampler.RecordAsync(trail, ct);
            trail.Should().NotContain(w => w.Op == "cert-rotation" && w.Phase == "start",
                "no rotation may start while all three node cert keys match");

            // Исходные факты расхождения для условий cert-error и R8: персональные
            // ключи всех трёх managed-узлов отсутствуют при наличии отпечатков
            // /etcd/api/<name>; pending-restart нет (агенты работают на серте в памяти).
            foreach (var f in ordered)
            {
                var del = await Env.Gateway.DeleteAsync(Env.Endpoint,
                    EtcdDomainKeys.NodeServerCertKey(f.Name), prefix: false, ct);
                del.IsSuccess.Should().BeTrue(del.Error?.Message);
            }
            var certKeysBefore = await Env.Gateway.RangeAsync(
                Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            certKeysBefore.IsSuccess.Should().BeTrue(certKeysBefore.Error?.Message);
            (certKeysBefore.Value ?? []).Should().BeEmpty(
                "all three personal cert keys are absent (cert-error and R8 preconditions)");
            foreach (var f in ordered)
            {
                f.RuntimeThumbprint.Should().NotBeNullOrEmpty(
                    $"/etcd/api/{f.Name} still publishes the running cert thumbprint");
                var (up, _, _) = await ProbeHealthAsync(Env.NodeName(1), f.Name);
                up.Should().BeTrue($"{f.Name} remains healthy, no pending-restart");
            }

            // Подтверждение move-leader: отобранный по CreatedRevision кандидат
            // (самый старый managed) — текущий лидер etcd → до начала замены
            // передаёт лидерство здоровому голосующему managed с минимальным
            // CreatedRevision, отличным от текущего лидера
            // (arch/etcdnode/processes/l-etcdnode-server-cert.md §2).
            var moveTarget = ordered[1];
            await WaitUntilAsync(async () =>
            {
                await sampler.RecordAsync(trail, ct);
                var s = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
                var claim = await GetNoneAsync(EtcdDomainKeys.LeaderKey);
                var logs = await DockerBestEffortAsync($"logs --tail 5000 {ordered[0].Name}");
                return s.IsSuccess && s.Value.LeaderMemberId == moveTarget.MemberId
                    && claim.Value?.Value?.Contains(
                        $"\"instance\":\"{moveTarget.Name}\"", StringComparison.Ordinal) == true
                    && logs.Contains(
                        $"cert-rotation: transferred etcd leader from {ordered[0].Name} to {moveTarget.Name}",
                        StringComparison.Ordinal);
            }, ConvergenceBudgetSec,
                "move-leader from the oldest managed candidate to the next minimal CreatedRevision managed node", ct);
            trail.Count(w => w.Op == "cert-rotation" && w.Phase == "start").Should().Be(0,
                "no replacement may start before the leader candidate transfers etcd leadership");

            // Три последовательные замены: после каждой — все 5 условий полного
            // восстановления до старта следующей (spec.md §4.2, 08-operability.md §1).
            var replacementNames = new HashSet<string>(StringComparer.Ordinal);
            for (var step = 1; step <= 3; step++)
            {
                var oldFact = ordered[step - 1];
                string? newName = null;
                await WaitUntilAsync(async () =>
                {
                    await sampler.RecordAsync(trail, ct);
                    trail.Count(w => w.Op == "cert-rotation" && w.Phase == "start")
                        .Should().BeLessThanOrEqualTo(step, "only one replacement may start at a time");
                    var used = await OwnUsedNamesAsync(ct);
                    newName = used
                        .Where(u => !initialNames.Contains(u.Name) && !replacementNames.Contains(u.Name))
                        .OrderBy(u => u.ModRevision).ThenBy(u => u.Name, StringComparer.Ordinal)
                        .Select(u => u.Name).FirstOrDefault();
                    return newName is not null;
                }, ConvergenceBudgetSec, $"start of replacement #{step} ({oldFact.Name})", ct);
                replacementNames.Add(newName!);

                ReplacementRecovery? recovery = null;
                await WaitUntilAsync(async () =>
                {
                    await sampler.RecordAsync(trail, ct);
                    recovery = await ReadReplacementRecoveryAsync(
                        initialNames, [oldFact], 3, newName, ct);
                    if (!recovery.Recovered)
                        trail.Count(w => w.Op == "cert-rotation" && w.Phase == "start")
                            .Should().BeLessThanOrEqualTo(step,
                                "the next replacement must not start before the previous one recovers");
                    return recovery.Recovered;
                }, ConvergenceBudgetSec,
                    $"all five recovery conditions of replacement #{step} ({oldFact.Name} -> {newName})", ct);
                recovery!.StateRunning.Should().BeTrue("(1) new member is promoted and RUNNING");
                recovery.HealthOk.Should().BeTrue("(2) /healthz of the new node returns 200");
                recovery.ThumbprintOk.Should().BeTrue("(3) /etcd/api/<new> matches the new node cert key thumbprint");
                recovery.QuorumOk.Should().BeTrue("(4) etcd leader is known and quorum/composition are healthy");
                recovery.OldRemoved.Should().BeTrue("(5) old container, volumes, node keys and cert are deleted");
                recovery.NewName.Should().Be(newName);
            }

            // 3/3 applied и 0 осиротевших сертов: ровно три ключа живых managed-узлов.
            var final = await WaitForConvergedManagedAsync(3,
                "3/3 applied managed nodes after missing-cert-key rotation", ct);
            final.Should().NotContain(f => initialNames.Contains(f.Name),
                "all three original nodes must be replaced");
            var finalCerts = await Env.Gateway.RangeAsync(
                Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            finalCerts.IsSuccess.Should().BeTrue(finalCerts.Error?.Message);
            (finalCerts.Value ?? []).Select(kv =>
                    kv.Key[EtcdDomainKeys.EtcdNodeServerCertsPrefix.Length..])
                .Should().BeEquivalentTo(final.Select(f => f.Name),
                    "exactly 3 personal cert keys for the live managed nodes and no orphan certs");
            trail.Count(w => w.Op == "cert-rotation" && w.Phase == "start")
                .Should().BeGreaterThanOrEqualTo(3, "each of the three nodes must start one replacement");
        }
        catch
        {
            _failed = true;
            Env.MarkFailed();
            throw;
        }
        finally
        {
            try
            {
                await CaptureTelemetryAsync("rotation-missing-all-cert-keys");
            }
            finally
            {
                if (!_failed)
                    await CleanupOwnContourAsync(CancellationToken.None);
            }
        }
    }
}

// Общие примитивы live-leader сценариев: все хелперы работают только с
// окружением своего тестового класса (своя сеть, RunTag, InstallationId).
public abstract partial class PerNodeCertLiveTestBase
{
    protected async Task<string> CommonServerJsonAsync()
    {
        var common = await Env.GetAsync(EtcdDomainKeys.CertKey);
        common.IsSuccess.Should().BeTrue(common.Error?.Message);
        common.Value.Should().NotBeNull($"{EtcdDomainKeys.CertKey} must exist");
        return common.Value!.Value;
    }

    protected async Task<string> WaitForManagedNodeWithCertAsync(CancellationToken ct)
    {
        string? name = null;
        await WaitUntilAsync(async () =>
        {
            var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
            if (!members.IsSuccess) return false;
            var used = await OwnUsedNamesAsync(ct);
            var (managed, _) = EtcdContourMembers.Build(members.Value, used, Env.InstallationId);
            if (managed.Count != 1 || managed[0].Member.IsLearner) return false;
            var candidate = managed[0];
            if (!used.Any(u => u.Name == candidate.Name && u.NodeId == candidate.NodeId
                    && u.ModRevision == candidate.CreatedRevision)) return false;
            var nodes = await ReadNodesAsync(ct);
            if (!nodes.Nodes.Any(n => n.NodeId == candidate.NodeId
                    && n.State == ManagedNodeStates.Running
                    && n.PlacedOn is { Length: > 0 })) return false;
            var cert = await Env.GetAsync(EtcdDomainKeys.NodeServerCertKey(candidate.Name));
            if (cert.Value is null || !await ContainerExistsAsync(candidate.Name)) return false;
            name = candidate.Name;
            return true;
        }, ConvergenceBudgetSec, "one managed node with its server cert and RUNNING state", ct);
        return name!;
    }

    protected async Task<(IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes,
        IReadOnlyList<EtcdNodesParser.UsedName> Used)> ReadNodesAsync(CancellationToken ct)
    {
        var range = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.NodesPrefix, ct);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        var kvs = range.Value ?? [];
        return (EtcdNodesParser.Parse(kvs), EtcdNodesParser.ParseUsed(kvs));
    }

    protected async Task<IReadOnlyList<EtcdNodesParser.UsedName>> OwnUsedNamesAsync(CancellationToken ct)
        => (await ReadNodesAsync(ct)).Used
            .Where(u => EtcdNodeName.TryParse(u.Name, out var parts)
                        && parts.InstallationId == Env.InstallationId)
            .ToList();

    protected async Task<bool> ContainerExistsAsync(string name)
    {
        try
        {
            var id = (await Env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {name}")).Trim();
            return id.Length > 0;
        }
        catch (ApplicationException e) when (IsMissingDockerObject(e.Message))
        {
            return false;
        }
    }

    protected static bool IsMissingDockerObject(string message)
        => message.Contains("No such object", StringComparison.OrdinalIgnoreCase)
           || message.Contains("No such container", StringComparison.OrdinalIgnoreCase);

    protected async Task<string?> ContainerIdAsync(string name)
    {
        try
        {
            var id = (await Env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {name}")).Trim();
            return id.Length > 0 ? id : null;
        }
        catch (ApplicationException e) when (IsMissingDockerObject(e.Message))
        {
            return null;
        }
    }

    protected async Task<bool> VolumeExistsAsync(string name)
    {
        try
        {
            return (await Env.DockerCliAsync($"volume inspect {name}")).Trim().Length > 0;
        }
        catch (ApplicationException e) when (e.Message.Contains("No such volume", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
    }

    protected sealed record LiveNodeFact(
        string Name, string NodeId, ulong ModRevision, ulong MemberId,
        string ContainerId, string CertJson, string RuntimeThumbprint);

    protected sealed record WorkPhase(string Op, string Phase, long UpdatedUnix, long ModRevision, string? LastError);

    protected sealed record ConfigDeclaration(long ConfigModRevision);

    protected sealed record RestoredMismatch(LiveNodeFact Facts);

    // Снимок всех фактов одного managed-узла: used, member, контейнер, ключ
    // серта и отпечаток discovery в одном наборе чтений.
    protected async Task<LiveNodeFact> ReadNodeFactAsync(string name, CancellationToken ct)
    {
        var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
        members.IsSuccess.Should().BeTrue(members.Error?.Message);
        var used = await OwnUsedNamesAsync(ct);
        var u = used.SingleOrDefault(x => x.Name == name);
        u.Should().NotBeNull($"/etcd/nodes/used/{name} must exist");
        var member = members.Value.SingleOrDefault(m => m.Name == name);
        member.Should().NotBeNull($"member {name} must exist");
        var containerId = await ContainerIdAsync(name);
        containerId.Should().NotBeNull($"container {name} must exist");
        var cert = await Env.GetAsync(EtcdDomainKeys.NodeServerCertKey(name));
        cert.Value.Should().NotBeNull($"cert of {name} must exist");
        var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + name);
        api.Value.Should().NotBeNull($"discovery of {name} must exist");
        using var doc = JsonDocument.Parse(api.Value!.Value);
        var thumb = doc.RootElement.GetProperty("cert_thumbprint").GetString();
        return new LiveNodeFact(name, u!.NodeId, u.ModRevision, member!.Id,
            containerId!, cert.Value!.Value, thumb!);
    }

    // Проверка полной неизменности второго узла пары, пока первый не восстановился.
    // Возвращает false только в коротком окне RemoveAsync (member уже выведен,
    // tombstone REMOVING ещё не записан); при фактической замене узла падает ассертом.
    protected async Task<bool> NodeUnchangedAsync(LiveNodeFact expected, CancellationToken ct)
    {
        var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
        members.IsSuccess.Should().BeTrue(members.Error?.Message);
        var used = await OwnUsedNamesAsync(ct);
        var nodes = await ReadNodesAsync(ct);
        var certs = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        var etcdRange = await Env.Gateway.RangeAsync(Env.Endpoint, "/etcd/", ct);
        var byKey = (etcdRange.Value ?? []).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

        nodes.Nodes.Should().NotContain(n => n.NodeId == expected.NodeId
            && n.State == ManagedNodeStates.Removing,
            $"{expected.Name} must not become a tombstone before the first replacement recovers");
        var u = used.SingleOrDefault(x => x.Name == expected.Name);
        u.Should().NotBeNull($"{expected.Name} must stay in /etcd/nodes/used/ until recovery of the first node");
        u!.NodeId.Should().Be(expected.NodeId);
        u.ModRevision.Should().Be(expected.ModRevision, "used record of the untouched node must not be rewritten");
        var member = members.Value.SingleOrDefault(m => m.Id == expected.MemberId);
        byKey.GetValueOrDefault(EtcdDomainKeys.StateKey(expected.NodeId))?.Trim('"')
            .Should().Be(ManagedNodeStates.Running, $"{expected.Name} state must stay RUNNING");
        if (member is null)
            return false; // окно между member remove и записью tombstone REMOVING
        member.Name.Should().Be(expected.Name);
        (await ContainerIdAsync(expected.Name)).Should().Be(expected.ContainerId,
            $"container of {expected.Name} must not be replaced");
        var certKv = (certs.Value ?? []).SingleOrDefault(kv =>
            kv.Key == EtcdDomainKeys.NodeServerCertKey(expected.Name));
        certKv.Should().NotBeNull($"cert key of {expected.Name} must exist");
        certKv!.Value.Should().Be(expected.CertJson, $"cert key of {expected.Name} must not be rewritten by the leader");
        var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + expected.Name);
        // /etcd/api/<name> держится lease (TTL 15 с): возможна транзиентная
        // пауза продления без перезапуска агента, повторяем на следующем поллинге.
        if (api.Value is null)
            return false;
        using var doc = JsonDocument.Parse(api.Value!.Value);
        doc.RootElement.GetProperty("cert_thumbprint").GetString().Should().Be(expected.RuntimeThumbprint,
            $"runtime thumbprint of {expected.Name} must stay unchanged");
        return true;
    }

    // Ожидание полной сходимости N managed-узлов (promoted RUNNING, совпадение
    // отпечатков discovery и персональных ключей сертов, контейнеры на месте,
    // без tombstone/сироток), с возвратом снимка фактов по каждому узлу.
    protected async Task<List<LiveNodeFact>> WaitForConvergedManagedAsync(
        int expected, string because, CancellationToken ct)
    {
        var facts = new List<LiveNodeFact>();
        await WaitUntilAsync(async () =>
        {
            var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
            if (!members.IsSuccess) return false;
            var status = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
            if (!status.IsSuccess || status.Value.LeaderMemberId is null) return false;
            var used = await OwnUsedNamesAsync(ct);
            var (managed, external) = EtcdContourMembers.Build(members.Value, used, Env.InstallationId);
            var config = EtcdConfigJson.Parse((await Env.GetAsync(EtcdDomainKeys.ConfigKey)).Value?.Value ?? "");
            if (managed.Count != expected || config?.Nodes != expected || external.Count < 3)
                return false;
            if (managed.Any(m => m.Member.IsLearner)) return false;
            var nodes = await ReadNodesAsync(ct);
            if (nodes.Nodes.Count != expected
                || nodes.Nodes.Any(n => n.State != ManagedNodeStates.Running))
                return false;
            var certs = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            if ((certs.Value ?? []).Count != expected) return false;
            var certByKey = (certs.Value ?? []).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var list = new List<LiveNodeFact>();
            foreach (var m in managed)
            {
                var u = used.SingleOrDefault(x => x.Name == m.Name && x.NodeId == m.NodeId);
                if (u is null) return false;
                var certJson = certByKey.GetValueOrDefault(EtcdDomainKeys.NodeServerCertKey(m.Name));
                var material = certJson is null ? null : ApiTlsJson.ParseWorkerServer(certJson);
                if (material is null) return false;
                var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + m.Name);
                if (api.Value is null) return false;
                using var doc = JsonDocument.Parse(api.Value.Value);
                var thumb = doc.RootElement.TryGetProperty("cert_thumbprint", out var t) ? t.GetString() : null;
                if (thumb != Thumbprint(material.CertPem)) return false;
                var containerId = await ContainerIdAsync(m.Name);
                if (containerId is null) return false;
                list.Add(new LiveNodeFact(m.Name, m.NodeId, u.ModRevision, m.Member.Id,
                    containerId, certJson!, thumb!));
            }

            facts = list.OrderBy(f => f.ModRevision).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
            return true;
        }, ConvergenceBudgetSec, because, ct);
        return facts;
    }

    // Канонические факты etcd/Docker для всех 5 условий полного восстановления
    // замены (spec.md §4.2, arch/etcdnode/08-operability.md §1:81–93). Общий
    // хелпер обоих сценариев ротации; pinnedReplacementName фиксирует имя первого
    // нового узла, чтобы начатая сразу после этого замена следующего не подменила
    // проверяемый факт.
    protected sealed record ReplacementRecovery(
        bool StateRunning, bool HealthOk, bool ThumbprintOk, bool QuorumOk, bool OldRemoved,
        string? NewName)
    {
        public bool Recovered => StateRunning && HealthOk && ThumbprintOk && QuorumOk && OldRemoved;
    }

    protected async Task<ReplacementRecovery> ReadReplacementRecoveryAsync(
        IReadOnlyCollection<string> initialNames,
        IReadOnlyCollection<LiveNodeFact> oldFacts,
        int expectedNodes,
        string? pinnedReplacementName,
        CancellationToken ct)
    {
        var membersNow = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
        if (!membersNow.IsSuccess) return new(false, false, false, false, false, pinnedReplacementName);
        var statusNow = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
        if (!statusNow.IsSuccess) return new(false, false, false, false, false, pinnedReplacementName);
        var usedNow = await OwnUsedNamesAsync(ct);
        var fresh = usedNow
            .Where(u => !initialNames.Contains(u.Name))
            .OrderBy(u => u.ModRevision).ThenBy(u => u.Name, StringComparer.Ordinal)
            .ToList();
        var newName = pinnedReplacementName ?? fresh.FirstOrDefault()?.Name;
        if (newName is null) return new(false, false, false, false, false, null);
        var freshEntry = usedNow.SingleOrDefault(u => u.Name == newName);
        if (freshEntry is null) return new(false, false, false, false, false, newName);
        var etcdRange = await Env.Gateway.RangeAsync(Env.Endpoint, "/etcd/", ct);
        if (!etcdRange.IsSuccess) return new(false, false, false, false, false, newName);
        var byKey = (etcdRange.Value ?? []).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var certs = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        if (!certs.IsSuccess) return new(false, false, false, false, false, newName);
        var certByKey = (certs.Value ?? []).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var (managed, external) = EtcdContourMembers.Build(membersNow.Value, usedNow, Env.InstallationId);

        // (1) новый member promoted и state=RUNNING (только новый узел)
        var freshMember = membersNow.Value.SingleOrDefault(m => m.Name == newName);
        var freshState = byKey.GetValueOrDefault(EtcdDomainKeys.StateKey(freshEntry.NodeId))?.Trim('"');
        var stateRunning = freshMember is { IsLearner: false }
            && freshState == ManagedNodeStates.Running;
        // (2) /healthz нового узла отвечает 200
        var (up, _, _) = await ProbeHealthAsync(Env.NodeName(1), newName);
        var healthOk = up;
        // (3) /etcd/api/<new> == отпечаток нового ключа серта
        var newCertJson = certByKey.GetValueOrDefault(EtcdDomainKeys.NodeServerCertKey(newName));
        var newMaterial = newCertJson is null ? null : ApiTlsJson.ParseWorkerServer(newCertJson);
        string? discoveredThumb = null;
        if (byKey.TryGetValue(EtcdDomainKeys.ApiPrefix + newName, out var apiJson))
        {
            using var doc = JsonDocument.Parse(apiJson);
            discoveredThumb = doc.RootElement.TryGetProperty("cert_thumbprint", out var thumb)
                ? thumb.GetString()
                : null;
        }

        var thumbprintOk = newMaterial is not null && discoveredThumb is { Length: > 0 }
            && discoveredThumb == Thumbprint(newMaterial.CertPem);
        // (4) кворум и состав контура в норме
        var config = EtcdConfigJson.Parse(byKey.GetValueOrDefault(EtcdDomainKeys.ConfigKey) ?? "");
        var quorumOk = statusNow.Value.LeaderMemberId is { } leader
            && membersNow.Value.Any(m => m.Id == leader)
            && config?.Nodes == expectedNodes
            && external.Count >= 3
            && external.Count + managed.Count >= 3;
        // (5) полная замена доведена до конца: старый контейнер, тома, ключи
        // ноды и серт удалены. Глобальное отсутствие tombstone/осиротевших
        // ключей проверяется вызывающими сценариями, чтобы окно восстановления
        // первого узла не сужалось из-за немедленного старта замены второго.
        var oldRemoved = oldFacts.Count > 0
            && await AllOldFactsRemovedAsync(oldFacts, byKey, certByKey, membersNow.Value);

        return new(stateRunning, healthOk, thumbprintOk, quorumOk, oldRemoved, newName);
    }

    private async Task<bool> AllOldFactsRemovedAsync(
        IReadOnlyCollection<LiveNodeFact> oldFacts,
        Dictionary<string, string> byKey,
        Dictionary<string, string> certByKey,
        IReadOnlyList<EtcdMember> members)
    {
        foreach (var old in oldFacts)
        {
            if (await ContainerExistsAsync(old.Name)
                || await VolumeExistsAsync($"{old.Name}-data")
                || await VolumeExistsAsync($"{old.Name}-snapshots")
                || byKey.ContainsKey(EtcdDomainKeys.StateKey(old.NodeId))
                || byKey.ContainsKey(EtcdDomainKeys.PlacedOnKey(old.NodeId))
                || byKey.ContainsKey(EtcdDomainKeys.UsedNameKey(old.Name))
                || certByKey.ContainsKey(EtcdDomainKeys.NodeServerCertKey(old.Name))
                || members.Any(m => m.Name == old.Name))
                return false;
        }

        return true;
    }

    // Запись валидного персонального серта на то же <name> из общего CA
    // (/workers/api_tls/etcdnode) — имитация CERT_MISMATCH без изменения рантайма.
    protected async Task<string> InjectCertMismatchAsync(string nodeName, CancellationToken ct)
    {
        var common = ApiTlsJson.ParseServer(await CommonServerJsonAsync());
        common.Should().NotBeNull("common key must carry the root CA material");
        using var caCert = X509Certificate2.CreateFromPem(common!.ClientCaPem!);
        var ca = new ApiTlsCaMaterial(common.ClientCaPem!, common.ClientCaKeyPem!);
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            ca, nodeName, [nodeName, "localhost", "host.docker.internal"], [Loopback], DateTimeOffset.UtcNow);
        using var issued = X509Certificate2.CreateFromPem(certPem, keyPem);
        ApiTlsValidator.IsServer(issued, caCert,
            [nodeName, "localhost", "host.docker.internal"], [Loopback], DateTimeOffset.UtcNow)
            .Should().BeTrue("injected mismatch cert must be a valid server cert on the same node name");
        var json = ApiTlsJson.SerializeWorkerServer(new ApiTlsWorkerServerMaterial(
            certPem, keyPem, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), "it-live"));
        var put = await Env.Gateway.PutAsync(Env.Endpoint,
            EtcdDomainKeys.NodeServerCertKey(nodeName), json, null, ct);
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
        return json;
    }

    // Если агент перезапустился (watchdog/DNS-пауза) и при старте подхватил
    // инъекционный серт, расхождение отпечатков самозалечилось без ротации;
    // если кандидат заменён/исчез посторонней ротацией, повторно инъецируем
    // расхождение на новом активном не-лидере в порядке CreatedRevision.
    // Возвращает актуальные факты кандидата либо null, если инъекционное
    // расхождение ещё действует и повторной инъекции не требуется.
    protected async Task<RestoredMismatch?> RestoreMismatchIfSelfHealedAsync(
        LiveNodeFact candidate, IReadOnlyCollection<string> excludeNames, CancellationToken ct)
    {
        var cert = await Env.GetAsync(EtcdDomainKeys.NodeServerCertKey(candidate.Name));
        if (cert.Value?.Value == candidate.CertJson)
        {
            var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + candidate.Name);
            if (api.Value is not null)
            {
                using var doc = JsonDocument.Parse(api.Value.Value);
                var thumb = doc.RootElement.TryGetProperty("cert_thumbprint", out var t) ? t.GetString() : null;
                var injectedMaterial = ApiTlsJson.ParseWorkerServer(candidate.CertJson);
                if (injectedMaterial is not null && thumb == Thumbprint(injectedMaterial.CertPem))
                {
                    var fresh = await InjectCertMismatchAsync(candidate.Name, ct);
                    return new RestoredMismatch(candidate with
                    {
                        CertJson = fresh, RuntimeThumbprint = thumb!,
                    });
                }
            }

            // Инъекционное расхождение ещё действует: повторной инъекции нет.
            return null;
        }

        // Ключ серта перезаписан/удалён: проверяем, жив ли ещё сам узел.
        var used = await OwnUsedNamesAsync(ct);
        var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
        if (!members.IsSuccess) return null;
        if (used.Any(u => u.Name == candidate.Name)
            || members.Value.Any(m => m.Name == candidate.Name))
        {
            var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + candidate.Name);
            using var doc = api.Value is null ? null : JsonDocument.Parse(api.Value.Value);
            var runtimeThumb = doc?.RootElement.TryGetProperty("cert_thumbprint", out var t) == true
                ? t.GetString() ?? candidate.RuntimeThumbprint
                : candidate.RuntimeThumbprint;
            var fresh = await InjectCertMismatchAsync(candidate.Name, ct);
            return new RestoredMismatch(candidate with
            {
                CertJson = fresh, RuntimeThumbprint = runtimeThumb,
            });
        }

        var replacement = await FindActiveNonLeaderAsync(
            excludeNames.Append(candidate.Name).ToHashSet(StringComparer.Ordinal), ct);
        if (replacement is null) return null;
        var injected = await InjectCertMismatchAsync(replacement.Name, ct);
        return new RestoredMismatch(replacement with { CertJson = injected });
    }

    // Активный не-лидер без действующего расхождения, пригодный для повторной
    // инъекции: порядок детерминированный — по возрастанию CreatedRevision.
    protected async Task<LiveNodeFact?> FindActiveNonLeaderAsync(
        IReadOnlyCollection<string> excludeNames, CancellationToken ct)
    {
        var status = await Env.Gateway.StatusAsync(Env.Endpoint, ct);
        if (!status.IsSuccess || status.Value.LeaderMemberId is not { } leaderId) return null;
        var members = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
        if (!members.IsSuccess) return null;
        var used = await OwnUsedNamesAsync(ct);
        var nodes = await ReadNodesAsync(ct);
        var certs = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        if (!certs.IsSuccess) return null;
        var certByKey = (certs.Value ?? []).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        foreach (var u in used.OrderBy(u => u.ModRevision).ThenBy(u => u.Name, StringComparer.Ordinal))
        {
            if (excludeNames.Contains(u.Name)) continue;
            var member = members.Value.SingleOrDefault(m => m.Name == u.Name);
            if (member is null || member.Id == leaderId || member.IsLearner) continue;
            if (nodes.Nodes.Any(n => n.NodeId == u.NodeId && n.State != ManagedNodeStates.Running)) continue;
            var containerId = await ContainerIdAsync(u.Name);
            if (containerId is null) continue;
            var certJson = certByKey.GetValueOrDefault(EtcdDomainKeys.NodeServerCertKey(u.Name));
            var material = certJson is null ? null : ApiTlsJson.ParseWorkerServer(certJson);
            if (material is null) continue;
            var api = await Env.GetAsync(EtcdDomainKeys.ApiPrefix + u.Name);
            if (api.Value is null) continue;
            using var doc = JsonDocument.Parse(api.Value.Value);
            var thumb = doc.RootElement.TryGetProperty("cert_thumbprint", out var t) ? t.GetString() : null;
            if (thumb != Thumbprint(material.CertPem)) continue;
            return new LiveNodeFact(u.Name, u.NodeId, u.ModRevision, member.Id,
                containerId, certJson!, thumb!);
        }

        return null;
    }

    // Декларация состава через mTLS API лидера (arch/etcdnode/07-api.md §2).
    protected async Task<ConfigDeclaration> PutConfigViaApiAsync(int nodes, CancellationToken ct)
    {
        using var client = Env.CreateEtcdNodeApiClient(Env.NodeName(1));
        using var response = await client.PutAsJsonAsync("/api/etcd/config", new { nodes }, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK,
            $"PUT /api/etcd/config with nodes={nodes} must succeed");
        var kv = await Env.Gateway.GetAsync(Env.Endpoint, EtcdDomainKeys.ConfigKey, ct);
        kv.IsSuccess.Should().BeTrue(kv.Error?.Message);
        kv.Value.Should().NotBeNull("/etcd/config must exist after PUT /api/etcd/config");
        EtcdConfigJson.Parse(kv.Value!.Value)?.Nodes.Should().Be(nodes,
            "/etcd/config must carry the declared node count");
        return new ConfigDeclaration((long)kv.Value.ModRevision);
    }

    // Сэмплирование единственного ключа /etcd/work по MVCC-ревизиям: на каждом
    // шаге читаем текущую ревизию (/v3/maintenance/status) и опрашиваем ключ на
    // КАЖДОЙ промежуточной ревизии, фиксируя все различные значения и их
    // ModRevision. Короткоживущие фазы не теряются при редком поллинге.
    protected sealed class WorkTrailSampler(EtcdNodeLiveLeaderEnvironment env) : IDisposable
    {
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
        private string? _token;
        private ulong _lastRevision;
        private bool _initialized;

        public async Task InitializeAsync(CancellationToken ct)
        {
            var body = $$"""{"name":"root","password":{{JsonSerializer.Serialize(EtcdNodeLiveLeaderEnvironment.TestPassword)}}}""";
            using var response = await _http.PostAsync(env.Endpoint + "/v3/auth/authenticate",
                new StringContent(body, Encoding.UTF8, "application/json"), ct);
            response.IsSuccessStatusCode.Should().BeTrue(
                $"etcd authenticate must succeed for /etcd/work revision sampling: HTTP {(int)response.StatusCode}");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            _token = doc.RootElement.GetProperty("token").GetString();
            var status = await env.Gateway.StatusAsync(env.Endpoint, ct);
            status.IsSuccess.Should().BeTrue(status.Error?.Message);
            _lastRevision = status.Value.Revision ?? 0;
            _initialized = true;
        }

        public async Task RecordAsync(List<WorkPhase> trail, CancellationToken ct)
        {
            if (!_initialized) return;
            var status = await env.Gateway.StatusAsync(env.Endpoint, ct);
            if (!status.IsSuccess || status.Value.Revision is not { } head) return;
            for (var rev = _lastRevision + 1; rev <= head; rev++)
            {
                var body = JsonSerializer.Serialize(new
                {
                    key = ToB64(EtcdDomainKeys.WorkKey),
                    range_end = ToB64(PrefixEnd(EtcdDomainKeys.WorkKey)),
                    revision = rev.ToString(CultureInfo.InvariantCulture),
                });
                using var request = new HttpRequestMessage(HttpMethod.Post, env.Endpoint + "/v3/kv/range")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                if (_token is not null) request.Headers.TryAddWithoutValidation("Authorization", _token);
                using var response = await _http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                {
                    // Компактификация ревизий etcd не должна навсегда блокировать
                    // сэмплер: фиксируем факт и переходим к самой старой доступной
                    // ревизии; прочие отказы повторяем на следующем шаге.
                    var errorBody = await response.Content.ReadAsStringAsync(ct);
                    if (response.StatusCode == HttpStatusCode.BadRequest
                        && errorBody.Contains("required revision has been compacted", StringComparison.Ordinal))
                    {
                        var compacted = 0UL;
                        using (var err = JsonDocument.Parse(errorBody))
                        {
                            if (err.RootElement.TryGetProperty("compact_revision", out var cr)
                                && ulong.TryParse(cr.GetString(), out var parsed))
                                compacted = parsed;
                        }

                        // Etcd не возвращает compact_revision в ошибке range:
                        // читаем фактическую границу компактификации из status.
                        if (compacted == 0)
                        {
                            using var statusRequest = new HttpRequestMessage(
                                HttpMethod.Post, env.Endpoint + "/v3/maintenance/status")
                            {
                                Content = new StringContent("{}"),
                            };
                            if (_token is not null)
                                statusRequest.Headers.TryAddWithoutValidation("Authorization", _token);
                            using var statusResponse = await _http.SendAsync(statusRequest, ct);
                            if (statusResponse.IsSuccessStatusCode)
                            {
                                using var st = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync(ct));
                                if (st.RootElement.TryGetProperty("compactRevision", out var cr)
                                    && ulong.TryParse(cr.GetString(), out var parsed))
                                    compacted = parsed;
                            }
                        }

                        var telemetryDir = $"/tmp/datacluster-pernode-cert-{env.RunTag}";
                        Directory.CreateDirectory(telemetryDir);
                        await File.AppendAllTextAsync($"{telemetryDir}/work-trail-compacted.txt",
                            $"from={rev} head={head} compact_revision={compacted} error={errorBody}\n", ct);
                        _lastRevision = compacted > 0 ? Math.Max(rev - 1, compacted) : head;
                        break;
                    }

                    // Транзиентный отказ: не пропускаем ревизию, повторим на следующем шаге.
                    _lastRevision = rev - 1;
                    return;
                }

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (!doc.RootElement.TryGetProperty("kvs", out var kvs)) continue;
                foreach (var kv in kvs.EnumerateArray())
                {
                    var keyB64 = kv.TryGetProperty("key", out var k) ? k.GetString() : null;
                    if (keyB64 != ToB64(EtcdDomainKeys.WorkKey)) continue;
                    var modRev = kv.TryGetProperty("mod_revision", out var m)
                        && ulong.TryParse(m.GetString(), out var parsed) ? parsed : 0;
                    if (modRev != rev) continue;
                    var valueB64 = kv.TryGetProperty("value", out var v) ? v.GetString() : null;
                    if (valueB64 is null) continue;
                    var value = Encoding.UTF8.GetString(Convert.FromBase64String(valueB64));
                    var phase = ParseWorkPhase(value, (long)modRev);
                    if (phase is null)
                    {
                        var telemetryDir = $"/tmp/datacluster-pernode-cert-{env.RunTag}";
                        Directory.CreateDirectory(telemetryDir);
                        await File.AppendAllTextAsync($"{telemetryDir}/work-trail-nonjournal.txt",
                            $"rev={rev} value={value}\n", ct);
                        continue;
                    }

                    if (trail.Count == 0 || trail[^1].ModRevision != phase.ModRevision)
                        trail.Add(phase);
                }

                _lastRevision = rev;
            }
        }

        public void Dispose() => _http.Dispose();

        private static string ToB64(string value)
            => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

        private static string PrefixEnd(string prefix)
        {
            var bytes = Encoding.UTF8.GetBytes(prefix);
            for (var i = bytes.Length - 1; i >= 0; i--)
            {
                if (bytes[i] != 0xFF)
                {
                    bytes[i]++;
                    return Convert.ToBase64String(bytes[..(i + 1)]);
                }
            }

            return "";
        }
    }

    // Формат журнала фаз /etcd/work: {"op","phase","updated_unix","instance","last_error"?}
    // (EtcdWorkJournal.cs:7–9). Прочие значения на этой ревизии не являются фазой.
    protected static WorkPhase? ParseWorkPhase(string value, long modRevision)
    {
        using var doc = JsonDocument.Parse(value);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("op", out var op)
            || !root.TryGetProperty("phase", out var phase))
            return null;
        return new WorkPhase(
            op.GetString() ?? "",
            phase.GetString() ?? "",
            root.TryGetProperty("updated_unix", out var u) ? u.GetInt64() : 0,
            modRevision,
            root.TryGetProperty("last_error", out var e) && e.ValueKind == JsonValueKind.String
                ? e.GetString()
                : null);
    }

    // env managed-контейнера: PEM-материал временного серта и публичный CA.
    protected async Task<Dictionary<string, string>> ReadContainerEnvAsync(string containerName)
    {
        var inspect = await Env.DockerCliAsync($"inspect {containerName}");
        using var doc = JsonDocument.Parse(inspect);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in doc.RootElement[0].GetProperty("Config").GetProperty("Env").EnumerateArray())
        {
            var line = item.GetString() ?? "";
            var eq = line.IndexOf('=');
            if (eq > 0)
                result[line[..eq]] = line[(eq + 1)..];
        }

        return result;
    }

    protected static (string CertPem, string KeyPem, string ClientCaPem) TempEnvMaterial(
        Dictionary<string, string> containerEnv)
    {
        containerEnv.TryGetValue("ETCDNODE_API_TLS_CERT", out var cert).Should().BeTrue(
            "managed container must carry the temporary server cert in ETCDNODE_API_TLS_CERT");
        containerEnv.TryGetValue("ETCDNODE_API_TLS_KEY", out var key).Should().BeTrue(
            "managed container must carry the temporary server key in ETCDNODE_API_TLS_KEY");
        containerEnv.TryGetValue("ETCDNODE_API_TLS_CLIENT_CA", out var ca).Should().BeTrue(
            "managed container must carry the common client CA in ETCDNODE_API_TLS_CLIENT_CA");
        return (cert!, key!, ca!);
    }

    protected static void AssertTempEnvCertContract(
        string nodeName, string tempCertPem, string tempKeyPem, string tempClientCaPem,
        string expectedClientCaPem, DateTimeOffset? notBeforeFloor,
        string permanentThumbprint, string commonThumbprint)
    {
        tempClientCaPem.ReplaceLineEndings("\n").Trim()
            .Should().Be(expectedClientCaPem.ReplaceLineEndings("\n").Trim(),
                "env client CA must be the public client_ca_pem of /workers/api_tls/etcdnode");
        using var cert = X509Certificate2.CreateFromPem(tempCertPem, tempKeyPem);
        using var ca = X509Certificate2.CreateFromPem(expectedClientCaPem);
        cert.Subject.Should().Be($"CN={nodeName}", "temporary env cert CN is the container name");
        var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        san.EnumerateDnsNames().Should().ContainSingle().Which.Should().Be(nodeName,
            "SAN only contains <name>");
        san.EnumerateIPAddresses().Should().BeEmpty();
        cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().ContainSingle().Which.Should().Be("1.3.6.1.5.5.7.3.1", "EKU serverAuth");
        var notBefore = new DateTimeOffset(cert.NotBefore.ToUniversalTime());
        var notAfter = new DateTimeOffset(cert.NotAfter.ToUniversalTime());
        if (notBeforeFloor is { } floor)
            notBefore.Should().BeOnOrAfter(floor.AddMinutes(-1), "notBefore=now");
        (notAfter - notBefore).Should().Be(TimeSpan.FromMinutes(5), "temporary cert lifetime is 5 minutes");
        ApiTlsValidator.IsServer(cert, ca, [nodeName], [], DateTimeOffset.UtcNow).Should().BeTrue(
            "temporary cert is signed by the common root CA from /workers/api_tls/etcdnode");
        var tempThumbprint = Thumbprint(tempCertPem);
        tempThumbprint.Should().NotBe(permanentThumbprint,
            "temporary env cert is not the permanent node cert");
        tempThumbprint.Should().NotBe(commonThumbprint,
            "temporary env cert is not the common server cert");
    }

    protected sealed record ProbeCase(string Name, string Method, string Path, string? Identity, string? Body = null);
    protected sealed record ProbeResult(string Name, int Status, string Body, string Thumbprint);

    // Проба HTTPS-грани managed-узла из внешнего узла сети контура с проверкой
    // цепочки сервера к общему CA и снятием отпечатка поданного сервера.
    protected async Task<Dictionary<string, ProbeResult>> ProbeManagedApiAsync(
        string probeContainer,
        string targetName,
        IReadOnlyList<ProbeCase> cases,
        IReadOnlyDictionary<string, (string CertPem, string KeyPem)> identities,
        CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            target = targetName,
            ca = Env.ApiCaPem,
            identities = identities.ToDictionary(
                kv => kv.Key,
                kv => new { cert = kv.Value.CertPem, key = kv.Value.KeyPem }),
            cases = cases.Select(c => new
            {
                name = c.Name, method = c.Method, path = c.Path, identity = c.Identity, body = c.Body,
            }),
        });
        var scriptB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(PythonProbeScript));
        var psi = new ProcessStartInfo("docker",
            $"exec -i {probeContainer} python3 -c \"import base64;exec(base64.b64decode('{scriptB64}'))\"")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(psi)!;
        await process.StandardInput.WriteAsync(payload);
        await process.StandardInput.FlushAsync();
        process.StandardInput.Close();
        var stdout = await process.StandardOutput.ReadToEndAsync(ct);
        var stderr = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0)
            throw new ApplicationException($"managed API probe exited {process.ExitCode}: {stderr}");
        var results = JsonSerializer.Deserialize<List<ProbeResult>>(stdout,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        results.Should().NotBeNull("python probe must return JSON results");
        return results!.ToDictionary(r => r.Name, StringComparer.Ordinal);
    }

    // Проба :8080/healthz managed-узла из внешнего узла сети контура:
    // открытая TLS-грань, код 200, тело Healthy/Degraded и отпечаток сервера.
    protected async Task<(bool Up, string Output, string Thumbprint)> ProbeHealthAsync(string probeContainer, string nodeName)
    {
        var script = "import hashlib,http.client,ssl; "
            + "ctx=ssl._create_unverified_context(); "
            + $"c=http.client.HTTPSConnection('{nodeName}',8080,context=ctx,timeout=2); "
            + "c.request('GET','/healthz'); "
            + "r=c.getresponse(); body=r.read().decode(); "
            + "print(r.status); print(body); print(hashlib.sha256(c.sock.getpeercert(binary_form=True)).hexdigest())";
        try
        {
            var output = await Env.DockerCliAsync($"exec {probeContainer} python3 -c \"{script}\"");
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return (lines.Length > 0 && lines[0] == "200"
                    && (lines.Length < 2 || lines[1] is "Healthy" or "Degraded"),
                output.Trim(), lines.Length > 2 ? lines[2] : "");
        }
        catch (ApplicationException e)
        {
            return (false, e.Message, "");
        }
    }

    protected static async Task WaitUntilAsync(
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

    protected static string Thumbprint(string certPem)
    {
        using var cert = X509Certificate2.CreateFromPem(certPem);
        return Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();
    }

    protected async Task<string> DockerBestEffortAsync(string args)
    {
        try
        {
            return await Env.DockerCliAsync(args);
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
    protected async Task CaptureTelemetryAsync(string scenario)
    {
        // Телеметрия — лучшее усилие: отказ записи не должен прерывать finally,
        // пропускать зачистку или подменять причину падения сценария.
        try
        {
            var dir = $"/tmp/datacluster-pernode-cert-{Env.RunTag}";
            Directory.CreateDirectory(dir);
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var prefix = $"{dir}/{scenario}-{stamp}";
            var containers = (await DockerBestEffortAsync(
                $"ps -a --filter network={Env.NetworkName} --format \"{{{{.Names}}}}\"")).Trim();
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
            var nodes = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.NodesPrefix, CancellationToken.None);
            var certs = await Env.Gateway.RangeAsync(
                Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, CancellationToken.None);
            var leader = await GetNoneAsync(EtcdDomainKeys.LeaderKey);
            var config = await GetNoneAsync(EtcdDomainKeys.ConfigKey);
            var api = await Env.Gateway.RangeAsync(Env.Endpoint, EtcdDomainKeys.ApiPrefix, CancellationToken.None);
            var etcdView = $"/etcd/leader={leader.Value?.Value ?? "<none>"}\n"
                + $"/etcd/config={config.Value?.Value ?? "<none>"}\n"
                + $"/etcd/work={work.Value?.Value ?? "<none>"}\n"
                + $"/etcd/api/={FormatKv(api.Value)}\n"
                + $"/etcd/nodes/={FormatKv(nodes.Value)}\n"
                + $"/workers/api_tls/servers/etcdnode/={RedactCertValues(certs.Value)}";
            await File.WriteAllTextAsync(prefix + "-etcd.txt", etcdView);
        }
        catch (Exception)
        {
            // Телеметрия — лучшее усилие, teardown продолжается.
        }
    }

    protected static string FormatKv(IReadOnlyList<Kv>? kvs)
        => kvs is null || kvs.Count == 0
            ? "<none>"
            : string.Join('\n', kvs.Select(kv => $"{kv.Key}={kv.Value}"));

    protected static string RedactCertValues(IReadOnlyList<Kv>? kvs)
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
    protected async Task CleanupOwnContourAsync(CancellationToken ct)
    {
        await Env.Gateway.DeleteAsync(Env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(ProbeBudgetSec);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var list = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
            if (!list.IsSuccess) { await Task.Delay(500, ct); continue; }
            var used = await OwnUsedNamesAsync(ct);
            var (managed, _) = EtcdContourMembers.Build(list.Value, used, Env.InstallationId);
            if (managed.Count == 0) break;
            foreach (var m in managed)
                await Env.Gateway.MemberRemoveAsync(Env.Endpoint, m.Member.Id, ct);
            await Task.Delay(500, ct);
        }

        var finalMembers = await Env.Gateway.MemberListAsync(Env.Endpoint, ct);
        finalMembers.IsSuccess.Should().BeTrue(finalMembers.Error?.Message);
        var (_, leftUsed) = await ReadNodesAsync(ct);
        var (leftManaged, _) = EtcdContourMembers.Build(finalMembers.Value, leftUsed, Env.InstallationId);
        leftManaged.Should().BeEmpty("own managed members must leave raft before container cleanup");
        await Env.Gateway.DeleteAsync(Env.Endpoint, EtcdDomainKeys.NodesPrefix, prefix: true, ct);
        foreach (var u in leftUsed.Where(u => EtcdNodeName.TryParse(u.Name, out var p)
                                              && p.InstallationId == Env.InstallationId))
            await Env.Gateway.DeleteAsync(Env.Endpoint, EtcdDomainKeys.NodeServerCertKey(u.Name), prefix: false, ct);
        // Own-only: серт своего InstallationId может остаться без used-ключа,
        // когда CleanupOrphanKeysAsync удалил ключи ноды раньше teardown;
        // чужие installation ID и не-etcdnode серты не трогаем.
        var certKeys = await Env.Gateway.RangeAsync(
            Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        certKeys.IsSuccess.Should().BeTrue(certKeys.Error?.Message);
        foreach (var kv in certKeys.Value ?? [])
        {
            var certNodeName = kv.Key[EtcdDomainKeys.EtcdNodeServerCertsPrefix.Length..];
            if (EtcdNodeName.TryParse(certNodeName, out var parsed)
                && parsed.InstallationId == Env.InstallationId)
                await Env.Gateway.DeleteAsync(Env.Endpoint, kv.Key, prefix: false, ct);
        }
        await Env.CleanupOwnManagedObjectsAsync(ct);
        await Env.Gateway.DeleteAsync(Env.Endpoint, EtcdDomainKeys.WorkKey, prefix: false, ct);

        var certs = await Env.Gateway.RangeAsync(
            Env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        certs.IsSuccess.Should().BeTrue(certs.Error?.Message);
        (certs.Value ?? []).Should().BeEmpty("own node server cert keys must be removed by teardown");
        var config = await GetNoneAsync(EtcdDomainKeys.ConfigKey);
        config.Value.Should().BeNull("declaration must be removed by teardown");
    }

    protected async Task<Result<Kv?>> GetNoneAsync(string key)
        => await Env.Gateway.GetAsync(Env.Endpoint, key, CancellationToken.None);
}
