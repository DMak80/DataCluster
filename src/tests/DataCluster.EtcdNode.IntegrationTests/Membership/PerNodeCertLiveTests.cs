using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Tls;

namespace DataCluster.EtcdNode.IntegrationTests.Membership;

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
{
    // Существующий бюджет сходимости live-leader сценариев: 3 шага × 30 с,
    // поллинг с коротким интервалом, без фиксированных слипов.
    private const int ConvergenceBudgetSec = 90;
    private const int ProbeBudgetSec = 30;
    private static readonly IPAddress Loopback = IPAddress.Parse("127.0.0.1");

    // При падении фикстура сохраняет контейнеры/тома/сеть для разбора;
    // destructive-чистка в finally выполняется только на успешном исходе.
    private bool _failed;

    // Проба API managed-узла из внешнего узла сети контура: managed-контейнер
    // не публикует host-портов, поэтому HTTPS-запросы идут внутри docker-сети
    // через python3 (динамический порт 8080 не хардкодится на хосте).
    private const string PythonProbeScript = """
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
                var cert = await env.GetAsync(EtcdDomainKeys.NodeServerCertKey(candidate));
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
            var certs = await env.Gateway.RangeAsync(
                env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            certs.IsSuccess.Should().BeTrue(certs.Error?.Message);
            (certs.Value ?? []).Should().ContainSingle(kv => kv.Key == EtcdDomainKeys.NodeServerCertKey(nodeName!),
                "the temporary env cert is never written to etcd");

            // До чтения постоянного серта и перехода PROVISIONING → RUNNING
            // доступность ноды не декларируется: статус, /etcd/api/<name>,
            // /etcd/instances/<name>. /healthz без серта работает отдельно и
            // служит лишь проверкой готовности принимать запросы с новым сертом.
            var own = (await OwnUsedNamesAsync(ct)).Single(u => u.Name == nodeName);
            (await env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId))).Value?.Value.Trim('"')
                .Should().Be(ManagedNodeStates.Provisioning,
                    "node stays in PROVISIONING until its permanent cert is read");
            (await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}")).Value.Should().BeNull(
                "/etcd/api/<name> must not be written before the node cert is read");
            (await env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}")).Value.Should().BeNull(
                "/etcd/instances/<name> must not be written before the node cert is read");

            // После promote и ожидания полной готовности локального etcd агент
            // читает постоянный серт, переключается на него и публикует отпечаток.
            await WaitUntilAsync(async () =>
            {
                var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                if (!members.IsSuccess) return false;
                var used = await OwnUsedNamesAsync(ct);
                var (managed, _) = EtcdContourMembers.Build(members.Value, used, env.InstallationId);
                if (managed.Count != 1 || managed[0].Name != nodeName || managed[0].Member.IsLearner)
                    return false;
                var api = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
                if (api.Value is null) return false;
                using var apiDoc = JsonDocument.Parse(api.Value.Value);
                return apiDoc.RootElement.TryGetProperty("cert_thumbprint", out var thumb)
                       && thumb.GetString() == permanentThumbprint;
            }, ConvergenceBudgetSec, "managed member promote and /etcd/api/<name> with the node cert thumbprint", ct);

            var discovery = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
            discovery.Value.Should().NotBeNull();
            using var apiDoc = JsonDocument.Parse(discovery.Value!.Value);
            apiDoc.RootElement.GetProperty("cert_thumbprint").GetString().Should().Be(permanentThumbprint,
                "published thumbprint must match the node's own server cert");
            apiDoc.RootElement.GetProperty("cert_thumbprint").GetString().Should().NotBe(commonThumbprint,
                "managed node must not start on the common server cert");
            apiDoc.RootElement.GetProperty("cert_thumbprint").GetString().Should().NotBe(Thumbprint(tempCertPem),
                "managed node must not start on the temporary env cert");
            (await env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}")).Value?.Value.Trim('"')
                .Should().Be(nodeName, "instances key declares the node only after reading its permanent cert");
            (await env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId))).Value?.Value.Trim('"')
                .Should().Be(ManagedNodeStates.Running, "node reaches RUNNING after cert activation");

            // После подстановки постоянного серта 403-гейт снят, env-серт забыт:
            // другие клиентские серты с тем же корневым CA обслуживаются, новые
            // соединения получают постоянный серт узла, открытые грани работают
            // без клиентского серта.
            var (otherClientCert, otherClientKey) =
                Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "etcdnode");
            var results = await ProbeManagedApiAsync(env.NodeName(1), nodeName!,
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
            var own = (await OwnUsedNamesAsync(ct)).Single(u => u.Name == nodeName);
            var savedMaterial = ApiTlsJson.ParseClient(savedCertJson!);
            savedMaterial.Should().NotBeNull("saved node cert key must be valid JSON");

            // Переводим узел в PROVISIONING и удаляем ключ постоянного серта,
            // затем перезапускаем контейнер: агент стартует на временном env-серте,
            // но не может прочитать постоянный серт и не декларирует доступность.
            var provisioning = await env.PutAsync(
                EtcdDomainKeys.StateKey(own.NodeId), $"\"{ManagedNodeStates.Provisioning}\"");
            provisioning.IsSuccess.Should().BeTrue(provisioning.Error?.Message);
            var deleted = await env.Gateway.DeleteAsync(env.Endpoint, certKey, prefix: false, ct);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            var logsBeforeRestart = await DockerBestEffortAsync($"logs --tail 20000 {nodeName}");
            await env.DockerCliAsync($"restart {nodeName}");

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
            await WaitUntilAsync(async () =>
            {
                var (up, _) = await ProbeHealthAsync(env.NodeName(1), nodeName!);
                return up;
            }, ProbeBudgetSec, "healthz of the managed node on the temporary env cert", ct);

            var (otherClientCert, otherClientKey) =
                Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "etcdnode");
            var (adminClientCert, adminClientKey) =
                Api.TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel");
            var passwordBody = $$"""{"password":{{JsonSerializer.Serialize(EtcdNodeLiveLeaderEnvironment.TestPassword)}}}""";
            var results = await ProbeManagedApiAsync(env.NodeName(1), nodeName!,
            [
                new("healthz-open", "GET", "/healthz", null),
                new("metrics-open", "GET", "/metrics", null),
                new("discovery-open", "GET", "/api/discovery/nodes", null),
                new("discovery-with-cert", "GET", "/api/discovery/nodes", "harness"),
                new("password-other-ca", "POST", "/api/etcd/password", "other", passwordBody),
                new("config-harness", "GET", "/api/etcd/config", "harness"),
                new("config-other-ca", "GET", "/api/etcd/config", "other"),
                new("admin-config", "GET", "/api/admin-panel/config", "admin"),
            ],
            new Dictionary<string, (string CertPem, string KeyPem)>
            {
                ["harness"] = (env.EtcdNodeClientCertPem, env.EtcdNodeClientKeyPem),
                ["other"] = (otherClientCert, otherClientKey),
                ["admin"] = (adminClientCert, adminClientKey),
            }, ct);

            // Временный env-серт: только POST /api/etcd/password по клиентскому
            // сертификату (принимаются другие серты с тем же корневым CA),
            // остальные запросы по клиентскому сертификату → HTTP 403; открытые
            // грани без клиентского серта ограничению не подчиняются.
            results["healthz-open"].Status.Should().Be(200,
                "/healthz works without a client certificate as a readiness probe");
            results["healthz-open"].Thumbprint.Should().Be(tempThumbprint,
                "temporary env cert is served, with no fallback to the common cert");
            results["healthz-open"].Thumbprint.Should().NotBe(commonThumbprint,
                "managed node must not fall back to /workers/api_tls/etcdnode");
            results["metrics-open"].Status.Should().Be(200, "metrics open edge is not restricted");
            results["discovery-open"].Status.Should().Be(200, "discovery open edge is not restricted");
            results["discovery-with-cert"].Status.Should().Be(200,
                "discovery open edge is not restricted even with a client certificate");
            results["password-other-ca"].Status.Should().Be(200,
                "another client cert with the same root CA is accepted for POST /api/etcd/password");
            results["config-harness"].Status.Should().Be(403,
                "other requests by client cert are rejected with HTTP 403 on the temporary env cert");
            results["config-other-ca"].Status.Should().Be(403,
                "other requests by another client cert with the same CA are rejected with HTTP 403");
            results["admin-config"].Status.Should().Be(403,
                "other sections by client cert are rejected with HTTP 403 on the temporary env cert");

            // До чтения постоянного серта доступность ноды не декларируется:
            // статус остаётся PROVISIONING, lease-ключи /etcd/api/<name> и
            // /etcd/instances/<name> отсутствуют (протухают ≤15 с после рестарта).
            await WaitUntilAsync(async () =>
            {
                var api = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
                var instance = await env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}");
                return api.Value is null && instance.Value is null;
            }, ProbeBudgetSec, "no availability declaration while the permanent cert is missing", ct);
            (await env.GetAsync(EtcdDomainKeys.StateKey(own.NodeId))).Value?.Value.Trim('"')
                .Should().Be(ManagedNodeStates.Provisioning,
                    "node stays in PROVISIONING without its permanent cert");
            (await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}")).Value.Should().BeNull(
                "/etcd/api/<name> must not be written without the node cert");
            (await env.GetAsync($"{EtcdDomainKeys.InstancesPrefix}{nodeName}")).Value.Should().BeNull(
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
                    var restoredName = await WaitForManagedNodeWithCertAsync(cleanupCt);
                    restoredName.Should().Be(nodeName, "restored managed node must be declared again");
                    var api = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{nodeName}");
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

    // env managed-контейнера: PEM-материал временного серта и публичный CA.
    private async Task<Dictionary<string, string>> ReadContainerEnvAsync(string containerName)
    {
        var inspect = await env.DockerCliAsync($"inspect {containerName}");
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

    private static (string CertPem, string KeyPem, string ClientCaPem) TempEnvMaterial(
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

    private static void AssertTempEnvCertContract(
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

    private sealed record ProbeCase(string Name, string Method, string Path, string? Identity, string? Body = null);
    private sealed record ProbeResult(string Name, int Status, string Body, string Thumbprint);

    // Проба HTTPS-грани managed-узла из внешнего узла сети контура с проверкой
    // цепочки сервера к общему CA и снятием отпечатка поданного сервера.
    private async Task<Dictionary<string, ProbeResult>> ProbeManagedApiAsync(
        string probeContainer,
        string targetName,
        IReadOnlyList<ProbeCase> cases,
        IReadOnlyDictionary<string, (string CertPem, string KeyPem)> identities,
        CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            target = targetName,
            ca = env.ApiCaPem,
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
