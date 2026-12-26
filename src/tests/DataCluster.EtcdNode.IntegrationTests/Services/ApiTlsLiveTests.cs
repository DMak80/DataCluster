using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Services;

// T11: выпуск/перевыпуск сертов лидером и mTLS API (arch/etcdnode/processes/
// f-api-tls.md §2–§7). Сценарии независимы: reset только своих ключей/сервисов.
[Collection(EtcdNodeServicesCollection.Name)]
public sealed class ApiTlsLiveTests(EtcdNodeServicesEnvironment env)
{
    // SAN общего серта: каноническое ядро + внешние/стендовые имена member list
    // (arch/etcdnode/00-etcd-contract.md §1), без managed-имён из /etcd/nodes/used/.
    private string[] CanonicalDns =>
    [
        "etcdnode", "etcd-seed", "localhost", "host.docker.internal",
        env.NodeName(1), env.NodeName(2), env.NodeName(3),
    ];
    private static readonly IPAddress CanonicalIp = IPAddress.Parse("127.0.0.1");

    // Ожидаемое managed-имя нового узла: не включается в SAN общего серта.
    private const string ExpectedManagedName = "etcd-node-00a3-7f3c9a21b4e60d58";

    [Fact]
    public async Task Leader_IssuesClientCert_ForApiClientService()
    {
        await env.ResetScenarioAsync("issue");
        var name = env.ServiceName("issue");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);

            var key = $"/workers/api_tls/clients/{name}";
            var material = await WaitClientMaterialAsync(name);
            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            using var ca = X509Certificate2.CreateFromPem(env.ApiCaPem);

            cert.Subject.Should().Contain($"CN={name}");
            ApiTlsValidator.IsClient(cert, ca, DateTimeOffset.UtcNow).Should().BeTrue();
            material.UpdatedBy.Should().Be("etcdnode");
            var server = ApiTlsJson.ParseServer(await ServerJsonAsync())!;
            server.ClientCaPem.Should().Be(env.ApiCaPem);
            server.ClientCaKeyPem.Should().Be(env.ApiCaKeyPem);
        }
        finally
        {
            await env.CleanupScenarioAsync("issue");
        }
    }

    [Fact]
    public async Task ValidClientCert_IsNotRewritten()
    {
        await env.ResetScenarioAsync("valid");
        var name = env.ServiceName("valid");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            var original = await WaitClientMaterialAsync(name);
            await WaitForTwoTicksAsync("valid");

            var current = await WaitClientMaterialAsync(name, requireExisting: true);
            current.CertPem.Should().Be(original.CertPem, "valid client cert is not rewritten");
            current.KeyPem.Should().Be(original.KeyPem);
            current.UpdatedUnix.Should().Be(original.UpdatedUnix);
        }
        finally
        {
            await env.CleanupScenarioAsync("valid");
        }
    }

    [Fact]
    public async Task BrokenClientCert_IsReissued()
    {
        await env.ResetScenarioAsync("broken");
        var name = env.ServiceName("broken");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            var before = await WaitClientMaterialAsync(name);
            var beforeThumb = Thumbprint(before.CertPem);
            await env.Gateway.PutAsync(
                env.Endpoint, $"/workers/api_tls/clients/{name}", "{broken",
                null, TestContext.Current.CancellationToken);

            var after = await WaitClientMaterialAsync(name, expectedThumb: beforeThumb);
            after.CertPem.Should().NotBe(before.CertPem, "broken client cert is reissued");
            Thumbprint(after.CertPem).Should().NotBe(beforeThumb);
            after.UpdatedBy.Should().Be("etcdnode");
        }
        finally
        {
            await env.CleanupScenarioAsync("broken");
        }
    }

    [Fact]
    public async Task IncompleteServerSan_IsReissued()
    {
        await env.ResetScenarioAsync("server-san");
        try
        {
            var incomplete = ApiTlsCertificateFactory.IssueServer(
                new ApiTlsCaMaterial(env.ApiCaPem, env.ApiCaKeyPem),
                [env.NodeName(1), env.NodeName(2), env.NodeName(3)],
                [System.Net.IPAddress.Parse("127.0.0.1")],
                DateTimeOffset.UtcNow);
            var incompleteJson = JsonSerializer.Serialize(new
            {
                cert_pem = incomplete.CertPem,
                key_pem = incomplete.KeyPem,
                client_ca_pem = env.ApiCaPem,
                client_ca_key_pem = env.ApiCaKeyPem,
                updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                updated_by = "it-server-san",
            });
            await env.Gateway.PutAsync(
                env.Endpoint, EtcdDomainKeys.CertKey, incompleteJson, null,
                TestContext.Current.CancellationToken);

            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < deadline)
            {
                var server = ApiTlsJson.ParseServer(await ServerJsonAsync())!;
                using var cert = X509Certificate2.CreateFromPem(server.CertPem, server.KeyPem);
                var dns = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
                    .SelectMany(e => e.EnumerateDnsNames())
                    .ToArray();
                var ips = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
                    .SelectMany(e => e.EnumerateIPAddresses())
                    .ToArray();
                if (CanonicalDns.All(name => dns.Contains(name, StringComparer.Ordinal))
                    && ips.Contains(CanonicalIp))
                    break;
                await Task.Delay(250, TestContext.Current.CancellationToken);
            }

            var reissued = ApiTlsJson.ParseServer(await ServerJsonAsync())!;
            reissued.UpdatedBy.Should().Be("etcdnode");
            using var serverCert = X509Certificate2.CreateFromPem(reissued.CertPem, reissued.KeyPem);
            serverCert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
                .SelectMany(e => e.EnumerateDnsNames())
                .Should().Contain(CanonicalDns);
            serverCert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
                .SelectMany(e => e.EnumerateIPAddresses())
                .Should().Contain(CanonicalIp);

            var used = await env.Gateway.RangeAsync(
                env.Endpoint, EtcdDomainKeys.UsedNamesPrefix, TestContext.Current.CancellationToken);
            used.IsSuccess.Should().BeTrue(used.Error?.Message);
            var usedNames = EtcdNodesParser.ParseUsed(used.Value).Select(u => u.Name).ToArray();
            var san = serverCert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
                .ToArray();
            var sanDns = san.SelectMany(e => e.EnumerateDnsNames()).ToArray();
            var sanIps = san.SelectMany(e => e.EnumerateIPAddresses()).ToArray();
            sanDns.Should().BeEquivalentTo(CanonicalDns,
                "the common cert SAN is exactly the canonical core plus external node names");
            sanIps.Should().Equal(new[] { CanonicalIp });
            if (usedNames.Length > 0)
                sanDns.Should().NotContain(usedNames,
                    "managed names from /etcd/nodes/used/ are excluded from the common cert SAN");
            sanDns.Should().NotContain(ExpectedManagedName,
                "the expected managed node name is excluded from the common cert SAN");

            var logs = await DockerLogsAsync();
            logs.Should().Contain("node restart required", "server cert reissue is observable in leader logs");
        }
        finally
        {
            await RestoreServerJsonAsync();
        }
    }

    [Fact]
    public async Task CommonServerCert_NotReissued_WhenUsedManagedNameAppears()
    {
        var usedKey = EtcdDomainKeys.UsedNameKey(ExpectedManagedName);
        await env.ResetScenarioAsync("used-name");
        try
        {
            // Фикстура стартует с неполным SAN: сначала дожидаемся канонического
            // перевыпуска, чтобы он не был принят за эффект used-записи.
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var server = ApiTlsJson.ParseServer(await ServerJsonAsync())!;
                using var cert = X509Certificate2.CreateFromPem(server.CertPem, server.KeyPem);
                var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().ToArray();
                var dns = san.SelectMany(e => e.EnumerateDnsNames()).ToArray();
                var ips = san.SelectMany(e => e.EnumerateIPAddresses()).ToArray();
                return dns.Length == CanonicalDns.Length
                       && CanonicalDns.All(name => dns.Contains(name, StringComparer.Ordinal))
                       && ips.Length == 1 && ips[0].Equals(CanonicalIp);
            }, "canonical common server cert SAN");

            var before = ApiTlsJson.ParseServer(await ServerJsonAsync())!;
            var put = await env.Gateway.PutAsync(
                env.Endpoint, usedKey, "7f3c9a21b4e60d58", null,
                TestContext.Current.CancellationToken);
            put.IsSuccess.Should().BeTrue(put.Error?.Message);

            // Два тика f-api-tls наблюдаются по маркеру выпуска клиентских
            // сертов двух деклараций, без фиксированного sleep.
            await WaitForTwoTicksAsync("used-name");

            var after = ApiTlsJson.ParseServer(await ServerJsonAsync())!;
            after.UpdatedUnix.Should().Be(before.UpdatedUnix);
            after.CertPem.Should().Be(before.CertPem);
            after.KeyPem.Should().Be(before.KeyPem);
        }
        finally
        {
            var deleted = await env.Gateway.DeleteAsync(
                env.Endpoint, usedKey, prefix: false, TestContext.Current.CancellationToken);
            deleted.IsSuccess.Should().BeTrue(deleted.Error?.Message);
            await env.CleanupScenarioAsync("used-name");
        }
    }

    [Fact]
    public async Task ClientCertFromEtcd_UnknownCn_403()
    {
        await env.ResetScenarioAsync("mtls");
        var name = env.ServiceName("mtls");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            var material = await WaitClientMaterialAsync(name);
            using var client = CreateMtlsHttpClient(material);

            using var response = await client.GetAsync("/api/etcd/config", TestContext.Current.CancellationToken);

            ((int)response.StatusCode).Should().Be(403,
                "cert issued from etcd passes the CA chain, but its CN is not a section");
        }
        finally
        {
            await env.CleanupScenarioAsync("mtls");
        }
    }

    [Fact]
    public async Task ForeignClientCert_Api_401()
    {
        await env.ResetScenarioAsync("foreign-api");
        var name = env.ServiceName("foreign-api");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            await WaitClientMaterialAsync(name);

            var foreignCa = Api.TestPki.GenerateCa("foreign-api-ca");
            var foreignCert = Api.TestPki.IssueCertificate(
                foreignCa.CaPem, foreignCa.CaKeyPem, name);
            var material = new ApiTlsClientMaterial(
                foreignCert.CertPem, foreignCert.KeyPem, 1, "foreign");
            using var client = CreateMtlsHttpClient(material);

            using var response = await client.GetAsync("/api/etcd/config", TestContext.Current.CancellationToken);

            ((int)response.StatusCode).Should().Be(401, "a foreign CA client cert is rejected");
        }
        finally
        {
            await env.CleanupScenarioAsync("foreign-api");
        }
    }

    private async Task<string> ServerJsonAsync()
    {
        var read = await env.Gateway.GetAsync(
            env.Endpoint, EtcdDomainKeys.CertKey, TestContext.Current.CancellationToken);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        read.Value.Should().NotBeNull("server API TLS key must exist");
        return read.Value!.Value;
    }

    private async Task RestoreServerJsonAsync()
        => await env.Gateway.PutAsync(
            env.Endpoint, EtcdDomainKeys.CertKey, env.BaselineServerJson, null,
            TestContext.Current.CancellationToken);

    private async Task<ApiTlsClientMaterial> WaitClientMaterialAsync(
        string name,
        bool requireExisting = false,
        string? expectedThumb = null)
    {
        var key = $"/workers/api_tls/clients/{name}";
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var originalThumb = expectedThumb;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var read = await env.Gateway.GetAsync(
                env.Endpoint, key, TestContext.Current.CancellationToken);
            read.IsSuccess.Should().BeTrue(read.Error?.Message);
            if (read.Value is not null)
            {
                var material = ApiTlsJson.ParseClient(read.Value.Value);
                if (material is not null
                    && (originalThumb is null || Thumbprint(material.CertPem) != originalThumb))
                    return material;
            }
            else if (requireExisting)
            {
                throw new InvalidOperationException($"client cert {key} disappeared");
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"client cert {key} was not issued within 30 s");
    }

    // Две свежие декларации — наблюдаемый маркер двух тиков f-api-tls без sleep.
    private async Task WaitForTwoTicksAsync(string scenario)
    {
        foreach (var waiter in new[] { $"{scenario}-tick-1", $"{scenario}-tick-2" })
        {
            var name = env.ServiceName(waiter);
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            await WaitClientMaterialAsync(name);
            await env.CleanupScenarioAsync(waiter);
        }
    }

    private HttpClient CreateMtlsHttpClient(ApiTlsClientMaterial material)
    {
        var pem = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
        var handler = new SocketsHttpHandler
        {
            SslOptions = new()
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is X509Certificate2 received
                    && DataCluster.Shared.Tls.TlsChain.ValidateChain(
                        received, DataCluster.Shared.Tls.TlsMaterial.LoadPem(env.ApiCaPem)),
                ClientCertificates = new X509CertificateCollection
                {
                    X509CertificateLoader.LoadPkcs12(
                        pem.Export(X509ContentType.Pkcs12), null),
                },
            },
        };
        return new HttpClient(handler) { BaseAddress = new Uri(env.ApiEndpoint) };
    }

    private async Task<string> DockerLogsAsync()
    {
        var result = "";
        foreach (var index in Enumerable.Range(1, 3))
            result += await DockerAsync($"logs {env.NodeName(index)}", okWhenMissing: true);
        return result;
    }

    private static string Thumbprint(string certPem)
    {
        var der = Convert.FromBase64String(string.Concat(certPem
            .Split('\n')
            .Where(line => !line.Contains("-----", StringComparison.Ordinal))
            .Select(line => line.Trim())));
        return Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                X509CertificateLoader.LoadCertificate(der).RawData)).ToLowerInvariant();
    }

    private static async Task<string> DockerAsync(string args, bool okWhenMissing)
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
        if (process.ExitCode == 0)
            return await stdoutTask;
        if (okWhenMissing)
            return "";
        throw new ApplicationException($"docker {args} exited {process.ExitCode}: {await stderrTask}");
    }
}
