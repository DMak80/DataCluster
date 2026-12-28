using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.IntegrationTests.Api;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Bootstrap;

// Живой бутстрап пароля seed (этап 13, часть 2, задача 1): seed с
// ETCDNODE_BOOTSTRAP_CA_PEM принимает POST /api/etcd/password от CN seed по
// временному CA, включает etcd auth, создаёт root, пишет ключи конфигурации и
// переключает доверие API на CA контура; после переключения временный CA/CN seed
// отклоняется, CN etcdnode по CA контура принимается.
[Collection(BootstrapSeedCollection.Name)]
public sealed class BootstrapPasswordLiveTests(BootstrapSeedEnvironment env)
{
    private static StringContent PasswordBody(string password) => new(
        $$"""{"password":{{JsonSerializer.Serialize(password)}}}""",
        Encoding.UTF8, "application/json");

    [Fact]
    public async Task Bootstrap_AcceptsPasswordViaTempCa_EnablesAuth_SwitchesTrust_AndWritesKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            // 1. До пароля auth выключен: анонимный range успешен.
            var beforeAuth = await env.AnonymousGateway.RangeAsync(env.EtcdEndpoint, "/etcd/", ct);
            beforeAuth.IsSuccess.Should().BeTrue(beforeAuth.Error?.Message);

            // 2. POST /api/etcd/password от CN seed по временному CA → 200.
            using (var bootstrap = env.CreateBootstrapApiClient())
            using (var response = await PostPasswordAsync(bootstrap, env, ct))
            {
                response.StatusCode.Should().Be(HttpStatusCode.OK,
                    "the seed accepts the password from CN 'seed' over the temporary CA");
                var body = await response.Content.ReadAsStringAsync(ct);
                body.Should().NotContain(BootstrapSeedEnvironment.TestPassword,
                    "the password is absent from the response");
            }

            // 3. Конец BOOTSTRAP_AUTH: анонимный запрос отклонён auth-ошибкой etcd.
            var authEnabled = false;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < deadline)
            {
                var probe = await env.AnonymousGateway.RangeAsync(env.EtcdEndpoint, "/etcd/config", ct);
                if (!probe.IsSuccess && probe.Error is EtcdHttpException { IsAuthError: true })
                {
                    authEnabled = true;
                    break;
                }

                await Task.Delay(1000, ct);
            }

            authEnabled.Should().BeTrue("etcd auth is enabled by the seed after password delivery");

            // 4. Конец BOOTSTRAP_WRITE: bootstrap-ключи записаны ((auth уже включён).
            var configReady = false;
            var installationReady = false;
            deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < deadline && !(configReady && installationReady))
            {
                var config = await env.Gateway.GetAsync(env.EtcdEndpoint, "/etcd/config", ct);
                var installation = await env.Gateway.GetAsync(
                    env.EtcdEndpoint, SettingsKeys.InstallationId, ct);
                configReady = config.IsSuccess && !string.IsNullOrEmpty(config.Value?.Value);
                installationReady = installation.IsSuccess
                                    && !string.IsNullOrEmpty(installation.Value?.Value);
                if (configReady && installationReady)
                    break;

                await Task.Delay(1000, ct);
            }

            configReady.Should().BeTrue("/etcd/config is written by BOOTSTRAP_WRITE");
            installationReady.Should().BeTrue(
                "/settings/etcdnode/installationId is written by BOOTSTRAP_WRITE");

            // 5. Credentialed assertions ключей конфигурации.
            (await ValueAsync("/etcd/config", ct)).Should().Contain("\"nodes\":0");
            (await ValueAsync(SettingsKeys.Mode, ct)).Should().Be("docker");
            (await ValueAsync(SettingsKeys.InstallationId, ct))
                .Should().MatchRegex(new Regex("^[0-9a-f]{4}$"));
            (await ValueAsync(SettingsKeys.AdminPanelPasswordHash, ct))
                .Should().Be(env.PanelPasswordHash);
            (await ValueAsync(SettingsKeys.DockerNetwork, ct)).Should().Be(env.NetworkName);
            var accessKey = await ValueAsync(SettingsKeys.S3WorkerEtcdBackupAccessKey, ct);
            var secretKey = await ValueAsync(SettingsKeys.S3WorkerEtcdBackupSecretKey, ct);
            accessKey.Should().MatchRegex(new Regex("^[0-9a-f]{32}$"));
            secretKey.Should().MatchRegex(new Regex("^[0-9a-f]{32}$"));
            accessKey.Should().NotBe(secretKey, "два независимых 16-байтовых CSPRNG-секрета");

            // Ответ панели /api/admin-panel/keys не раскрывает спец-пару.
            var (panelCertPem, panelKeyPem) =
                TestPki.IssueCertificate(env.ApiCaPem, env.ApiCaKeyPem, "adminpanel");
            using (var panel = env.CreateApiClientWithCert(panelCertPem, panelKeyPem))
            using (var panelResponse = await panel.PostAsync(
                "/api/admin-panel/keys",
                new StringContent("""{"prefixes":["/settings/s3worker/etcd-backup/"]}""",
                    Encoding.UTF8, "application/json"), ct))
            {
                panelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
                var panelBody = await panelResponse.Content.ReadAsStringAsync(ct);
                panelBody.Should().NotContain(accessKey);
                panelBody.Should().NotContain(secretKey);
                using var panelDoc = JsonDocument.Parse(panelBody);
                var items = panelDoc.RootElement.GetProperty("items").EnumerateArray().ToArray();
                items.Should().HaveCount(2);
                foreach (var item in items)
                {
                    item.TryGetProperty("value_b64", out _).Should().BeFalse("спец-пара маскируется полностью");
                    item.TryGetProperty("error", out _).Should().BeTrue();
                }
            }

            // Лидер перевыпускает серверный серт на первом тике после открытия
            // EtcdAuthGate (TestPki не ставит EKU serverAuth / IP-SAN 127.0.0.1),
            // сохраняя client_ca_pem/client_ca_key_pem из ApiCaKeyPem.
            var apiCertJson = "";
            deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < deadline)
            {
                apiCertJson = await ValueAsync("/workers/api_tls/etcdnode", ct);
                if (apiCertJson.Contains("\"updated_by\":\"etcdnode\"", StringComparison.Ordinal))
                    break;

                await Task.Delay(1000, ct);
            }

            using (var cert = JsonDocument.Parse(apiCertJson))
            {
                var root = cert.RootElement;
                root.GetProperty("updated_by").GetString().Should().Be("etcdnode");
                root.GetProperty("client_ca_pem").GetString().Should().Be(env.ApiCaPem);
                root.GetProperty("client_ca_key_pem").GetString().Should().Be(env.ApiCaKeyPem);
                var issued = root.GetProperty("cert_pem").GetString();
                issued.Should().NotBeNullOrEmpty();
                issued.Should().NotBe(env.ServerCertPem,
                    "the leader reissued the server certificate with EKU serverAuth and IP-SAN");
            }

            var clientCertJson = await ValueAsync("/workers/api_tls/clients/etcdnode", ct);
            using (var clientCert = JsonDocument.Parse(clientCertJson))
            {
                clientCert.RootElement.GetProperty("cert_pem").GetString().Should().NotBeNullOrEmpty();
                clientCert.RootElement.GetProperty("updated_by").GetString().Should().Be("etcdnode");
            }

            // 6. Переключение доверия: CA контура + CN etcdnode принимается,
            // временный CA + CN seed отклоняется (401).
            using var contour = env.CreateContourApiClient();
            var contourReady = false;
            deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            string? contourBody = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    using var response = await contour.GetAsync("/api/etcd/config", ct);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        contourBody = await response.Content.ReadAsStringAsync(ct);
                        if (contourBody.Contains("\"source\"", StringComparison.Ordinal))
                        {
                            contourReady = true;
                            break;
                        }
                    }
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException
                                          && !ct.IsCancellationRequested)
                {
                    // API перезапускается при переключении сертификата/доверия
                }

                await Task.Delay(1000, ct);
            }

            contourReady.Should().BeTrue(
                $"contour CN 'etcdnode' reads /api/etcd/config after trust switch: {contourBody}");

            using (var bootstrap = env.CreateBootstrapApiClient())
            using (var response = await bootstrap.GetAsync("/api/etcd/config", ct))
            {
                response.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                    "the temporary CA and CN 'seed' are rejected after the trust switch");
            }

            using (var response = await PostPasswordAsync(contour, env, ct))
            {
                response.StatusCode.Should().Be(HttpStatusCode.OK,
                    "the contour client CN 'etcdnode' repeats the same password idempotently");
            }

            // 7. Логи seed (оба потока, до удаления): фазы бутстрапа и без секретов.
            var logs = await env.SeedLogsAsync();
            logs.Should().NotBeEmpty("seed logs are captured before teardown");
            var lines = logs.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            lines.Count(l => l.Contains("etcd auth: пароль предложен (значение не логируется)",
                     StringComparison.Ordinal))
                .Should().Be(1, "the password is offered exactly once");
            lines.Count(l => l.Contains("BOOTSTRAP_WRITE: записано ключей:", StringComparison.Ordinal)
                             && l.Contains("доверие API переключено на CA контура", StringComparison.Ordinal))
                .Should().Be(1, "BOOTSTRAP_WRITE completes and switches trust exactly once");
            var authLine = logs.IndexOf("BOOTSTRAP_AUTH: учётка root создана, auth включён, клиент на кредах",
                StringComparison.Ordinal);
            var writeLine = logs.IndexOf("BOOTSTRAP_WRITE:", StringComparison.Ordinal);
            authLine.Should().BeGreaterThanOrEqualTo(0, "BOOTSTRAP_AUTH is logged");
            writeLine.Should().BeGreaterThan(authLine, "BOOTSTRAP_AUTH precedes BOOTSTRAP_WRITE");
            logs.Should().NotContain(BootstrapSeedEnvironment.TestPassword);
            logs.Should().NotContain(BootstrapSeedEnvironment.PanelPassword);
            logs.Should().NotContain("PRIVATE KEY");
            logs.Should().NotContain(accessKey);
            logs.Should().NotContain(secretKey);
        }
        catch
        {
            env.MarkFailed();
            throw;
        }
    }

    private async Task<string> ValueAsync(string key, CancellationToken ct)
    {
        var result = await env.Gateway.GetAsync(env.EtcdEndpoint, key, ct);
        result.IsSuccess.Should().BeTrue($"{key}: {result.Error?.Message}");
        result.Value?.Value.Should().NotBeNullOrEmpty($"{key} must have a non-empty value");
        return result.Value!.Value!;
    }

    // Повторы на старте агента и переключении доверия: 30 × 1 с (существующий паттерн).
    private static async Task<HttpResponseMessage> PostPasswordAsync(
        HttpClient client, BootstrapSeedEnvironment env, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        string? last = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var body = PasswordBody(BootstrapSeedEnvironment.TestPassword);
                var response = await client.PostAsync("/api/etcd/password", body, ct);
                if (response.StatusCode is not (HttpStatusCode.Unauthorized
                    or HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable))
                    return response;

                last = $"HTTP {(int)response.StatusCode}";
                response.Dispose();
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException
                                      && !ct.IsCancellationRequested)
            {
                last = e.Message;
            }

            await Task.Delay(1000, ct);
        }

        throw new TimeoutException(
            $"POST /api/etcd/password did not return 200 within 30 s: {last}");
    }
}
