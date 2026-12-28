using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Репликационное PKI кластера: peer-PKI ownS3 и PkiStore поверх канала 3
// (arch/s3worker/04-security.md §2, arch/s3-clusters/02-keys.md §1–§2, 06-secrets.md §2).
public sealed class PkiStoreTests
{
    private const string Cluster = "backups";
    private const string BaseUrl = "https://etcd-seed:8080";
    private static readonly DateTimeOffset Now =
        new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions CanonicalJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // Канал 3 в памяти: те же три операции, что и в SettingsRepositoryTests;
    // FirstWriterWins эмулирует проигрыш гонки (первый записавший — истина).
    private sealed class SettingsHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Value, ulong ModRevision, ulong Version)> _items
            = new(StringComparer.Ordinal);
        private ulong _revision;
        public bool FirstWriterWins { get; set; }
        public Action<SettingsHandler>? BeforeWrite { get; set; }
        public List<(string Key, string Value)> Writes { get; } = [];

        public void Seed(string key, string value)
        {
            _revision++;
            _items[key] = (value, _revision, 1);
        }

        public string? Read(string key) => _items.TryGetValue(key, out var item) ? item.Value : null;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/s3worker/settings":
                {
                    BeforeWrite?.Invoke(this);
                    var written = 0;
                    foreach (var element in doc.RootElement.GetProperty("items").EnumerateArray())
                    {
                        var key = element.GetProperty("key").GetString()!;
                        var value = Encoding.UTF8.GetString(
                            Convert.FromBase64String(element.GetProperty("value_b64").GetString()!));
                        Writes.Add((key, value));
                        if (FirstWriterWins && _items.ContainsKey(key))
                            continue;
                        _revision++;
                        var version = _items.TryGetValue(key, out var prev) ? prev.Version + 1 : 1;
                        _items[key] = (value, _revision, version);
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
                            Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value.Value)),
                            kv.Value.ModRevision, kv.Value.Version))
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

    private static (PkiStore Store, SettingsHandler Handler) NewStore(DateTimeOffset? now = null)
        => NewStore(new SettingsHandler(), now);

    private static (PkiStore Store, SettingsHandler Handler) NewStore(
        SettingsHandler handler, DateTimeOffset? now = null)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var repository = new SettingsRepository(http, BaseUrl);
        return (new PkiStore(repository, new FixedTimeProvider(now ?? Now)), handler);
    }

    private static void SeedFirstWriterCluster(SettingsHandler handler, string cluster, DateTimeOffset now)
    {
        var (caJson, caPrivatePem) = OwnS3PeerPki.CreateCa(cluster);
        var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
        var (cert, privatePem) = OwnS3PeerPki.IssueServer("orchestrator", trust, caPrivatePem, now);
        handler.Seed($"/s3/clusters/{cluster}/pki/ca", CaJson(cluster, trust.PublicKeyPem, caPrivatePem));
        handler.Seed($"/s3/clusters/{cluster}/pki/orchestrator", IssuedJson(cert.ToJson(), privatePem));
    }

    private static string CaJson(string name, string publicKeyPem, string privateKeyPem)
        => JsonSerializer.Serialize(new
        {
            name,
            publicKeyPem,
            private_key_pem = privateKeyPem,
        }, CanonicalJson);

    private static string IssuedJson(string certificateJson, string privateKeyPem)
        => JsonSerializer.Serialize(new
        {
            certificate = certificateJson,
            private_key_pem = privateKeyPem,
        }, CanonicalJson);

    private static bool PublicPrivateMatch(string publicPem, string privatePem)
    {
        using var pub = ECDsa.Create();
        using var priv = ECDsa.Create();
        pub.ImportFromPem(publicPem);
        priv.ImportFromPem(privatePem);
        return pub.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(priv.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public void PeerPki_CreateCaIssuesVerifiableCa()
    {
        var (caJson, caPrivatePem) = OwnS3PeerPki.CreateCa("demo");
        var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
        trust.Name.Should().Be("demo");
        trust.PublicKeyPem.Should().Contain("BEGIN PUBLIC KEY");
        caPrivatePem.Should().Contain("BEGIN PRIVATE KEY");
        PublicPrivateMatch(trust.PublicKeyPem, caPrivatePem).Should().BeTrue();
        JsonSerializer.Serialize(trust, CanonicalJson).Should().Contain("\"publicKeyPem\"");

        var (cert, privatePem) = OwnS3PeerPki.IssueServer("east1", trust, caPrivatePem, Now);
        OwnS3PeerPki.Verify(cert, trust, Now).Should().BeTrue();
        OwnS3PeerPki.Verify(cert, new OwnS3PeerPki.PeerTrustAnchor("other", trust.PublicKeyPem), Now)
            .Should().BeFalse();
        PublicPrivateMatch(cert.PublicKeyPem, privatePem).Should().BeTrue();
    }

    [Fact]
    public void PeerPki_IssueServerIsPerpetualAndVerifies()
    {
        var (caJson, caPrivatePem) = OwnS3PeerPki.CreateCa(Cluster);
        var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
        var (cert, privatePem) = OwnS3PeerPki.IssueServer("east1", trust, caPrivatePem, Now);

        cert.ExpiresAtUnixMs.Should().Be(0);
        cert.IssuedAtUnixMs.Should().Be(Now.ToUnixTimeMilliseconds());
        cert.CaName.Should().Be(Cluster);
        cert.Name.Should().Be("east1");
        cert.IsExpired(Now.AddYears(100)).Should().BeFalse();
        cert.CanonicalForm().Should().Be(
            $"east1\n{cert.PublicKeyPem}\n{cert.IssuedAtUnixMs}\n0\n{Cluster}");

        var roundTrip = OwnS3PeerPki.PeerCertificate.FromJson(cert.ToJson());
        roundTrip.Should().Be(cert);
        OwnS3PeerPki.Verify(roundTrip, trust, Now.AddYears(100)).Should().BeTrue();
        privatePem.Should().Contain("BEGIN PRIVATE KEY");
    }

    [Fact]
    public void PeerPki_TamperedSignatureFailsVerify()
    {
        var (caJson, caPrivatePem) = OwnS3PeerPki.CreateCa(Cluster);
        var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
        var (cert, _) = OwnS3PeerPki.IssueServer("east1", trust, caPrivatePem, Now);

        var tamperedChar = cert.Signature[0] == 'A' ? 'B' : 'A';
        OwnS3PeerPki.Verify(cert with { Signature = tamperedChar + cert.Signature[1..] }, trust, Now)
            .Should().BeFalse();
        OwnS3PeerPki.Verify(cert with { Name = "east2" }, trust, Now).Should().BeFalse();
        OwnS3PeerPki.Verify(cert with { Signature = "not-base64!!!" }, trust, Now).Should().BeFalse();
        OwnS3PeerPki.Verify(cert, trust with { PublicKeyPem = "not-a-pem" }, Now).Should().BeFalse();
        OwnS3PeerPki.Verify(cert with { ExpiresAtUnixMs = Now.ToUnixTimeMilliseconds() }, trust, Now)
            .Should().BeFalse();
    }

    [Fact]
    public async Task Pki_EnsureClusterIssuesCaAndOrchestratorOnce()
    {
        var (store, handler) = NewStore();
        var ca = (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;

        ca.Name.Should().Be(Cluster);
        PublicPrivateMatch(ca.PublicKeyPem, ca.CaPrivateKeyPem).Should().BeTrue();
        handler.Writes.Should().HaveCount(2);
        handler.Writes.Select(w => w.Key).Should().BeEquivalentTo(
            [$"/s3/clusters/{Cluster}/pki/ca", $"/s3/clusters/{Cluster}/pki/orchestrator"]);

        var caStored = JsonDocument.Parse(handler.Read($"/s3/clusters/{Cluster}/pki/ca")!);
        caStored.RootElement.GetProperty("name").GetString().Should().Be(Cluster);
        caStored.RootElement.GetProperty("publicKeyPem").GetString().Should().Be(ca.PublicKeyPem);
        caStored.RootElement.GetProperty("private_key_pem").GetString().Should().Be(ca.CaPrivateKeyPem);

        var orchValue = handler.Read($"/s3/clusters/{Cluster}/pki/orchestrator")!;
        var orchStored = JsonDocument.Parse(orchValue);
        var certJson = orchStored.RootElement.GetProperty("certificate").GetString()!;
        var privatePem = orchStored.RootElement.GetProperty("private_key_pem").GetString()!;
        var cert = OwnS3PeerPki.PeerCertificate.FromJson(certJson);
        cert.Name.Should().Be("orchestrator");
        cert.CaName.Should().Be(Cluster);
        cert.ExpiresAtUnixMs.Should().Be(0);
        var trust = new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem);
        OwnS3PeerPki.Verify(cert, trust, Now).Should().BeTrue();
        PublicPrivateMatch(cert.PublicKeyPem, privatePem).Should().BeTrue();

        var readCa = (await store.TryReadCaAsync(Cluster, CancellationToken.None)).Throw().Value;
        var readOrch = (await store.TryReadOrchestratorPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        readCa.Should().Be(ca);
        readOrch.Should().Be(new ClusterIssuedPki(certJson, privatePem));
    }

    [Fact]
    public async Task Pki_EnsureNodeIssuesCertificateNamedInstance()
    {
        var (store, handler) = NewStore();
        var ca = (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        var issued = (await store.EnsureNodePkiAsync(Cluster, "east1", ca, CancellationToken.None))
            .Throw().Value;
        var cert = OwnS3PeerPki.PeerCertificate.FromJson(issued.CertificateJson);
        cert.Name.Should().Be("east1");
        cert.CaName.Should().Be(Cluster);
        cert.ExpiresAtUnixMs.Should().Be(0);
        OwnS3PeerPki.Verify(cert, new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem), Now)
            .Should().BeTrue();
        PublicPrivateMatch(cert.PublicKeyPem, issued.PrivateKeyPem).Should().BeTrue();

        var readNode = (await store.TryReadNodePkiAsync(Cluster, "east1", CancellationToken.None))
            .Throw().Value;
        readNode.Should().Be(issued);

        // Имя «orchestrator» зарезервировано в PKI (arch/s3worker/07-api.md §3).
        (await store.EnsureNodePkiAsync(Cluster, "orchestrator", ca, CancellationToken.None))
            .IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task Pki_ReRunReusesExistingKeys()
    {
        var (store, handler) = NewStore();
        var ca = (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        var node = (await store.EnsureNodePkiAsync(Cluster, "east1", ca, CancellationToken.None))
            .Throw().Value;
        var writesAfterFirst = handler.Writes.Count;

        var caAgain = (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        var nodeAgain = (await store.EnsureNodePkiAsync(Cluster, "east1", caAgain, CancellationToken.None))
            .Throw().Value;

        caAgain.Should().Be(ca);
        nodeAgain.Should().Be(node);
        handler.Writes.Should().HaveCount(writesAfterFirst);
    }

    [Fact]
    public async Task Pki_OrchestratorWithoutCaFails()
    {
        var (store, handler) = NewStore();
        var (caJson, caPrivatePem) = OwnS3PeerPki.CreateCa(Cluster);
        var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
        var (cert, privatePem) = OwnS3PeerPki.IssueServer("orchestrator", trust, caPrivatePem, Now);
        handler.Seed($"/s3/clusters/{Cluster}/pki/orchestrator", IssuedJson(cert.ToJson(), privatePem));

        var result = await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None);
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain("BEGIN");
        handler.Writes.Should().BeEmpty();

        (await store.TryReadOrchestratorPkiAsync(Cluster, CancellationToken.None))
            .IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task Pki_CorruptCaIsDiagnostic()
    {
        var (store, handler) = NewStore();
        var (publicPem, _) = NewP256Pem();
        var (_, otherPrivatePem) = NewP256Pem();
        handler.Seed($"/s3/clusters/{Cluster}/pki/ca",
            CaJson(Cluster, publicPem, otherPrivatePem));

        var ensure = await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None);
        ensure.IsSuccess.Should().BeFalse();
        ensure.Error!.Message.Should().NotBeNullOrWhiteSpace();
        ensure.Error.Message.Should().NotContain("BEGIN");
        ensure.Error.Message.Should().NotContain(publicPem[10..30]);

        var readCa = await store.TryReadCaAsync(Cluster, CancellationToken.None);
        readCa.IsSuccess.Should().BeFalse();
        readCa.Error!.Message.Should().NotContain("BEGIN");
        handler.Writes.Should().BeEmpty();

        // Битый value_b64 не роняет тик и не перевыпускает CA.
        handler.Seed($"/s3/clusters/{Cluster}/pki/ca", "not-base64!!!");
        (await store.TryReadCaAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeFalse();
        (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeFalse();
        handler.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Pki_LostRaceUsesFirstWriter()
    {
        var (store, handler) = NewStore();
        handler.BeforeWrite = h =>
        {
            SeedFirstWriterCluster(h, Cluster, Now.AddSeconds(-1));
            var winnerCa = h.Read($"/s3/clusters/{Cluster}/pki/ca")!;
            using var caDoc = JsonDocument.Parse(winnerCa);
            var trust = new OwnS3PeerPki.PeerTrustAnchor(Cluster,
                caDoc.RootElement.GetProperty("publicKeyPem").GetString()!);
            var (cert, privatePem) = OwnS3PeerPki.IssueServer("east1", trust,
                caDoc.RootElement.GetProperty("private_key_pem").GetString()!, Now.AddSeconds(-1));
            h.Seed($"/s3/clusters/{Cluster}/nodes/east1/pki", IssuedJson(cert.ToJson(), privatePem));
        };
        handler.FirstWriterWins = true;

        var ca = (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        var winnerCaJson = handler.Read($"/s3/clusters/{Cluster}/pki/ca")!;
        using var winnerCaDoc = JsonDocument.Parse(winnerCaJson);
        ca.PublicKeyPem.Should().Be(winnerCaDoc.RootElement.GetProperty("publicKeyPem").GetString());
        ca.CaPrivateKeyPem.Should().Be(winnerCaDoc.RootElement.GetProperty("private_key_pem").GetString());
        (await store.TryReadOrchestratorPkiAsync(Cluster, CancellationToken.None))
            .Throw().Value.Should().NotBeNull();

        var node = (await store.EnsureNodePkiAsync(Cluster, "east1", ca, CancellationToken.None))
            .Throw().Value;
        node.Should().Be(new ClusterIssuedPki(
            JsonDocument.Parse(handler.Read($"/s3/clusters/{Cluster}/nodes/east1/pki")!)
                .RootElement.GetProperty("certificate").GetString()!,
            JsonDocument.Parse(handler.Read($"/s3/clusters/{Cluster}/nodes/east1/pki")!)
                .RootElement.GetProperty("private_key_pem").GetString()!));
    }

    [Fact]
    public async Task Pki_CertificateSurvivesNodeRecreate()
    {
        var (store, handler) = NewStore();
        var ca = (await store.EnsureClusterPkiAsync(Cluster, CancellationToken.None)).Throw().Value;
        var issued = (await store.EnsureNodePkiAsync(Cluster, "east2", ca, CancellationToken.None))
            .Throw().Value;
        var writesBeforeRecreate = handler.Writes.Count;

        // Пересоздание контейнера: новый экземпляр воркера читает тот же материал из etcd.
        var (recreated, _) = NewStore(handler);
        var readAgain = (await recreated.TryReadNodePkiAsync(Cluster, "east2", CancellationToken.None))
            .Throw().Value;
        var ensureAgain = (await recreated.EnsureNodePkiAsync(Cluster, "east2", ca, CancellationToken.None))
            .Throw().Value;
        readAgain.Should().Be(issued);
        ensureAgain.Should().Be(issued);
        handler.Writes.Should().HaveCount(writesBeforeRecreate);
    }

    private static (string PublicPem, string PrivatePem) NewP256Pem()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportSubjectPublicKeyInfoPem().Replace("\r\n", "\n"),
            ecdsa.ExportPkcs8PrivateKeyPem().Replace("\r\n", "\n"));
    }
}
