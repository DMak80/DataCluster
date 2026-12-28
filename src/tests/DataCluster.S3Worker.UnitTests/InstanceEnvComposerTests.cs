using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Композитор env инстанса ownS3 (arch/s3worker/04-security.md §3,
// arch/s3-clusters/06-secrets.md §2). Проверяются полный состав env,
// соответствие сертификата и trust-anchor, отказ без перегенерации секретов
// и отсутствие значений секретов/PEM в диагностике.
public sealed class InstanceEnvComposerTests
{
    private const string Cluster = "demo";
    private const string Instance = "east1";
    private const string Dns = "s3w-demo-east1";
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string SecretsKey = "/s3/clusters/demo/secrets";
    private static readonly DateTimeOffset Now =
        new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions CanonicalJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly ClusterSecrets CanonicalSecrets = new(
        "s3w-demo-root", "ROOT_PASSWORD_SENTINEL_0123456789012345",
        [
            new ClusterAccessKey("backups", "BACKUP_ACCESS_SENTINEL_0123456789012",
                "BACKUP_SECRET_SENTINEL_01234567890123", "read-write"),
            new ClusterAccessKey("panel", "PANEL_ACCESS_SENTINEL_012345678901234",
                "PANEL_SECRET_SENTINEL_012345678901235", "read-only"),
            new ClusterAccessKey("extra", "EXTRA_ACCESS_SENTINEL_01234567890123",
                "EXTRA_SECRET_SENTINEL_012345678901234", "read-only"),
        ]);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // Ин-мемориальный канал 3: три операции настроек, счётчик записей и
    // возможность подставить битое value_b64 для негативных кейсов.
    private sealed class SettingsHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Value, bool RawB64)> _items
            = new(StringComparer.Ordinal);
        private ulong _revision;
        public int WriteCount { get; private set; }

        public void Seed(string key, string value)
        {
            _revision++;
            _items[key] = (value, false);
        }

        public void SeedRawB64(string key, string valueB64)
        {
            _revision++;
            _items[key] = (valueB64, true);
        }

        public string? Snapshot(string key) => _items.TryGetValue(key, out var item) ? item.Value : null;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/s3worker/settings":
                {
                    var written = 0;
                    foreach (var element in doc.RootElement.GetProperty("items").EnumerateArray())
                    {
                        var key = element.GetProperty("key").GetString()!;
                        var value = Encoding.UTF8.GetString(
                            Convert.FromBase64String(element.GetProperty("value_b64").GetString()!));
                        _revision++;
                        _items[key] = (value, false);
                        WriteCount++;
                        written++;
                    }
                    return Respond($"{{\"written\":{written}}}");
                }
                case "/api/s3worker/settings/read":
                {
                    var prefixes = doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(p => p.GetString()!).ToArray();
                    var items = _items
                        .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                        .Select(kv => new SettingsReadItem(
                            kv.Key,
                            kv.Value.RawB64
                                ? kv.Value.Value
                                : Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value.Value)),
                            _revision, 1))
                        .ToArray();
                    return Respond(JsonSerializer.Serialize(new { items }, CanonicalJson));
                }
                default:
                    return Respond("{}", HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Respond(string body, HttpStatusCode status = HttpStatusCode.OK)
            => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class Fixture : IDisposable
    {
        public SettingsHandler Handler { get; } = new();
        public PkiStore Pki { get; }
        public InstanceEnvComposer Composer { get; }
        private readonly HttpClient _http;

        public Fixture(int reconcileIntervalSec = 0, ClusterSecrets? secrets = null, bool seedSecrets = true)
        {
            _http = new HttpClient(Handler) { BaseAddress = new Uri(BaseUrl) };
            var repository = new SettingsRepository(_http, BaseUrl);
            Pki = new PkiStore(repository, new FixedTimeProvider(Now));
            var secretsProvider = new ClusterSecretsStore(repository, ("", ""), _ => null);
            Composer = new InstanceEnvComposer(
                repository, secretsProvider, Pki,
                new S3WorkerOwnS3Options { ReplicationReconcileIntervalSec = reconcileIntervalSec });
            if (seedSecrets)
                Handler.Seed(SecretsKey, DomainJson.Canonical(secrets ?? CanonicalSecrets));
        }

        public void Dispose() => _http.Dispose();
    }

    private static async Task<IReadOnlyDictionary<string, string>> ComposeAsync(
        Fixture fixture)
        => (await fixture.Composer.ComposeAsync(
            Cluster, Instance, Dns, TestContext.Current.CancellationToken)).Throw().Value;

    private static bool KeyMatches(string publicPem, string privatePem)
    {
        using var pub = ECDsa.Create();
        using var priv = ECDsa.Create();
        pub.ImportFromPem(publicPem);
        priv.ImportFromPem(privatePem);
        return pub.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(priv.ExportSubjectPublicKeyInfo());
    }

    private static string IssuedJson(string certificateJson, string privateKeyPem)
        => JsonSerializer.Serialize(new
        {
            certificate = certificateJson,
            private_key_pem = privateKeyPem,
        }, CanonicalJson);

    [Fact]
    public async Task Env_ContainsRootAndIndexedAccessKeys()
    {
        using var fixture = new Fixture();
        var env = await ComposeAsync(fixture);

        env["OWNS3_DATA_DIR"].Should().Be("/data");
        env["OWNS3_ROOT_USER"].Should().Be(CanonicalSecrets.RootUser);
        env["OWNS3_ROOT_PASSWORD"].Should().Be(CanonicalSecrets.RootPassword);
        for (var i = 0; i < CanonicalSecrets.AccessKeys!.Count; i++)
        {
            var key = CanonicalSecrets.AccessKeys[i];
            env[$"OWNS3_ACCESS_KEYS__{i}__ACCESSKEY"].Should().Be(key.AccessKey);
            env[$"OWNS3_ACCESS_KEYS__{i}__SECRETKEY"].Should().Be(key.SecretKey);
            env[$"OWNS3_ACCESS_KEYS__{i}__POLICY"].Should().Be(key.Policy);
        }
        env.Keys.Should().NotContain(k => k.StartsWith("OWNS3_ACCESS_KEYS__3__", StringComparison.Ordinal));
        env.Keys.Should().NotContain(k => k.Contains("MESH", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Env_ContainsReplicationCertKeyTrustAndAdvertisedEndpoint()
    {
        using var fixture = new Fixture();
        var env = await ComposeAsync(fixture);

        env["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"].Should().Be($"http://{Dns}:9000");
        var ca = (await fixture.Pki.TryReadCaAsync(Cluster, TestContext.Current.CancellationToken))
            .Throw().Value!;
        var issued = (await fixture.Pki.TryReadNodePkiAsync(
            Cluster, Instance, TestContext.Current.CancellationToken))
            .Throw().Value!;
        env["OWNS3_REPLICATION_CERT"].Should().Be(issued.CertificateJson);
        env["OWNS3_REPLICATION_PRIVATE_KEY"].Should().Be(issued.PrivateKeyPem);
        env["OWNS3_REPLICATION_TRUST_CA"].Should().Be(
            new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem).ToJson());

        var cert = OwnS3PeerPki.PeerCertificate.FromJson(env["OWNS3_REPLICATION_CERT"]);
        cert.Name.Should().Be(Instance);
        cert.CaName.Should().Be(Cluster);
        cert.ExpiresAtUnixMs.Should().Be(0);
        OwnS3PeerPki.Verify(cert, new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem), Now)
            .Should().BeTrue();
        KeyMatches(cert.PublicKeyPem, env["OWNS3_REPLICATION_PRIVATE_KEY"]).Should().BeTrue();
    }

    [Fact]
    public async Task Env_ReconcileIntervalOnlyWhenPositive()
    {
        using (var fixture = new Fixture(reconcileIntervalSec: 0))
        {
            var env = await ComposeAsync(fixture);
            env.Should().NotContainKey("OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS");
        }

        using (var fixture = new Fixture(reconcileIntervalSec: 7200))
        {
            var env = await ComposeAsync(fixture);
            env["OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS"].Should().Be("7200");
        }
    }

    [Fact]
    public async Task Env_MissingSecretsFailsNoRegeneration()
    {
        // Отсутствие ключа: ни секретов, ни PKI не создаётся.
        using (var fixture = new Fixture(seedSecrets: false))
        {
            var result = await fixture.Composer.ComposeAsync(
                Cluster, Instance, Dns, TestContext.Current.CancellationToken);
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain(SecretsKey)
                .And.NotContain(CanonicalSecrets.RootPassword)
                .And.NotContain(CanonicalSecrets.AccessKeys![0].SecretKey);
            fixture.Handler.Snapshot(SecretsKey).Should().BeNull();
            fixture.Handler.Snapshot($"/s3/clusters/{Cluster}/pki/ca").Should().BeNull();
            fixture.Handler.WriteCount.Should().Be(0);
        }

        // Неполный ключ (нет обязательного backups/panel): отказ без перегенерации.
        using (var fixture = new Fixture(seedSecrets: false))
        {
            fixture.Handler.Seed(SecretsKey, DomainJson.Canonical(new ClusterSecrets(
                "s3w-demo-root", "INCOMPLETE_ROOT_SENTINEL",
                [new ClusterAccessKey("panel", "ak", "sk", "read-only")])));
            var result = await fixture.Composer.ComposeAsync(
                Cluster, Instance, Dns, TestContext.Current.CancellationToken);
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain(SecretsKey)
                .And.NotContain("INCOMPLETE_ROOT_SENTINEL");
            fixture.Handler.Snapshot(SecretsKey).Should().Contain("INCOMPLETE_ROOT_SENTINEL");
            fixture.Handler.WriteCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task Env_CorruptPkiFailsNoValuesInError()
    {
        // Битый CA: диагностика без PEM и значений секретов.
        using (var fixture = new Fixture())
        {
            fixture.Handler.SeedRawB64("/s3/clusters/demo/pki/ca", "NOT_BASE64!!!");
            var result = await fixture.Composer.ComposeAsync(
                Cluster, Instance, Dns, TestContext.Current.CancellationToken);
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain("value_b64 is invalid")
                .And.NotContain(CanonicalSecrets.RootPassword)
                .And.NotContain(CanonicalSecrets.AccessKeys![0].AccessKey)
                .And.NotContain("BEGIN PRIVATE KEY")
                .And.NotContain("BEGIN PUBLIC KEY");
        }

        // Инстансный сертификат с чужим приватным ключом: отказ без утечки PEM.
        using (var fixture = new Fixture())
        {
            (await fixture.Pki.EnsureClusterPkiAsync(
                Cluster, TestContext.Current.CancellationToken)).Throw();
            var (otherCaJson, otherCaPrivatePem) = OwnS3PeerPki.CreateCa("unused");
            var (otherCert, _) = OwnS3PeerPki.IssueServer(Instance,
                OwnS3PeerPki.PeerTrustAnchor.FromJson(otherCaJson), otherCaPrivatePem, Now);
            fixture.Handler.Seed($"/s3/clusters/demo/nodes/{Instance}/pki",
                IssuedJson(otherCert.ToJson(), "MISMATCHED_PRIVATE_KEY_SENTINEL"));
            var result = await fixture.Composer.ComposeAsync(
                Cluster, Instance, Dns, TestContext.Current.CancellationToken);
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().NotContain(CanonicalSecrets.RootPassword)
                .And.NotContain("MISMATCHED_PRIVATE_KEY_SENTINEL")
                .And.NotContain("BEGIN PRIVATE KEY");
        }
    }

    [Fact]
    public async Task Env_ReusesNodePkiOnRecompose()
    {
        using var fixture = new Fixture();
        var first = await ComposeAsync(fixture);
        var writesAfterFirst = fixture.Handler.WriteCount;

        var second = await ComposeAsync(fixture);
        second["OWNS3_REPLICATION_CERT"].Should().Be(first["OWNS3_REPLICATION_CERT"]);
        second["OWNS3_REPLICATION_PRIVATE_KEY"].Should().Be(first["OWNS3_REPLICATION_PRIVATE_KEY"]);
        second["OWNS3_REPLICATION_TRUST_CA"].Should().Be(first["OWNS3_REPLICATION_TRUST_CA"]);
        fixture.Handler.WriteCount.Should().Be(writesAfterFirst);

        var nodePki = (await fixture.Pki.TryReadNodePkiAsync(
            Cluster, Instance, TestContext.Current.CancellationToken))
            .Throw().Value!;
        nodePki.CertificateJson.Should().Be(first["OWNS3_REPLICATION_CERT"]);
        nodePki.PrivateKeyPem.Should().Be(first["OWNS3_REPLICATION_PRIVATE_KEY"]);
    }
}
