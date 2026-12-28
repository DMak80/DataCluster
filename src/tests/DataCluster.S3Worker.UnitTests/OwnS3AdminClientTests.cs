using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Админ-грань ownS3: SigV4 (../OwnS3/arch/owns3/03 §1), OWNS3-PEER-ECC-P256-SHA256
// (../OwnS3/arch/owns3/07 §2/§6), админ-маршруты и sync-report (07 §2/§10).
// Подписи сверяются независимым канонизатором и проверкой ECDSA P-256.
public sealed class OwnS3AdminClientTests
{
    private const string FixedUtc = "2026-12-20T12:00:00Z";
    private static readonly DateTimeOffset FixedDate = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly ClusterSecrets Secrets = new(
        "s3w-demo-root", "root-secret-value",
        [new ClusterAccessKey("panel", "panel-ak", "panel-sk", "read-only")]);

    private static Func<string, string?> FixedEnv => name =>
        name == "S3WORKER_OWNS3_ADMIN__FIXEDUTC" ? FixedUtc : null;

    private sealed record Captured(HttpRequestMessage Request, byte[] Body);

    private sealed class StubHandler(Func<HttpRequestMessage, byte[]?, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        public Captured? Last { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Last = new Captured(request, body);
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string json = "{}")
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (ClusterCaMaterial Ca, ClusterIssuedPki Orchestrator, OwnS3PeerPki.PeerCertificate Cert) NewPki()
    {
        var (caJson, caPrivate) = OwnS3PeerPki.CreateCa("demo");
        var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
        var (cert, privatePem) = OwnS3PeerPki.IssueServer("orchestrator", trust, caPrivate, FixedDate);
        return (new ClusterCaMaterial("demo", trust.PublicKeyPem, caPrivate),
            new ClusterIssuedPki(cert.ToJson(), privatePem), cert);
    }

    // ---- Независимый канонизатор/подписыватель по OwnS3.Protocol (для сверки) ----

    private static string HexSha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static byte[] Hmac(byte[] key, byte[] data) => HMACSHA256.HashData(key, data);

    private static string TrimAll(string value) => string.Join(" ",
        value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string EncodeValue(string value)
    {
        var sb = new StringBuilder();
        foreach (var c in value)
        {
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
                or '-' or '.' or '_' or '~')
            {
                sb.Append(c);
            }
            else if (c <= 0x7F)
            {
                sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            }
            else
            {
                foreach (var b in Encoding.UTF8.GetBytes(c.ToString()))
                    sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }

    private static string EncodePath(string rawPath)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < rawPath.Length;)
        {
            var c = rawPath[i];
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
                or '-' or '.' or '_' or '~' or '/')
            {
                sb.Append(c);
                i++;
            }
            else if (c == '%' && i + 2 < rawPath.Length
                && Uri.IsHexDigit(rawPath[i + 1]) && Uri.IsHexDigit(rawPath[i + 2]))
            {
                sb.Append(rawPath, i, 3);
                i += 3;
            }
            else
            {
                sb.Append(EncodeValue(c.ToString()));
                i++;
            }
        }
        return sb.ToString();
    }

    private static string CanonicalQuery(params (string Name, string Value)[] pairs) => string.Join("&", pairs
        .OrderBy(p => p.Name, StringComparer.Ordinal)
        .ThenBy(p => p.Value, StringComparer.Ordinal)
        .Select(p => $"{EncodeValue(p.Name)}={EncodeValue(p.Value)}"));

    private static string CanonicalRequest(
        string method, string path, string query,
        IReadOnlyList<(string Name, string Value)> headers, string payloadString)
    {
        var names = headers.Select(h => h.Name.ToLowerInvariant())
            .Distinct().Union(["host"]).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var block = new StringBuilder();
        foreach (var name in names)
        {
            var value = headers.First(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)).Value;
            block.Append(name).Append(':').Append(TrimAll(value)).Append('\n');
        }
        return $"{method.ToUpperInvariant()}\n{EncodePath(path)}\n{query}\n{block}\n" +
               $"{string.Join(";", names)}\n{payloadString}";
    }

    private static string SigV4Signature(string secret, string canonical, DateTimeOffset date)
    {
        var amzDate = date.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var scope = $"{amzDate[..8]}/us-east-1/s3/aws4_request";
        var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), Encoding.UTF8.GetBytes(amzDate[..8]));
        key = Hmac(key, Encoding.UTF8.GetBytes("us-east-1"));
        key = Hmac(key, Encoding.UTF8.GetBytes("s3"));
        key = Hmac(key, Encoding.UTF8.GetBytes("aws4_request"));
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{HexSha256(Encoding.UTF8.GetBytes(canonical))}";
        return Convert.ToHexString(Hmac(key, Encoding.UTF8.GetBytes(toSign))).ToLowerInvariant();
    }

    private static string Header(Captured captured, string name)
        => captured.Request.Headers.GetValues(name).Single();

    private static string VerifyPeerSignature(Captured captured, OwnS3PeerPki.PeerCertificate cert)
    {
        var auth = Header(captured, "Authorization");
        const string algorithm = "OWNS3-PEER-ECC-P256-SHA256";
        auth.Should().StartWith($"{algorithm} Credential={cert.Name}, " +
            "SignedHeaders=host;x-owns3-peer-date;x-owns3-peer-content-sha256, Signature=");
        var signature = auth[(auth.IndexOf("Signature=", StringComparison.Ordinal) + "Signature=".Length)..];
        var peerDate = Header(captured, "x-owns3-peer-date");
        var bodyHash = Header(captured, "x-owns3-peer-content-sha256");
        var path = captured.Request.RequestUri!.AbsolutePath;
        var canonical = CanonicalRequest(captured.Request.Method.Method, path, string.Empty,
            [("host", captured.Request.RequestUri!.Authority),
                ("x-owns3-peer-date", peerDate), ("x-owns3-peer-content-sha256", bodyHash)], bodyHash);
        var toSign = $"{algorithm}\n{peerDate}\n{HexSha256(Encoding.UTF8.GetBytes(canonical))}";
        using var publicKey = ECDsa.Create();
        publicKey.ImportFromPem(cert.PublicKeyPem);
        publicKey.VerifyData(Encoding.UTF8.GetBytes(toSign), Convert.FromBase64String(signature),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            .Should().BeTrue();
        return signature;
    }

    [Fact]
    public async Task SigV4_CanonicalHeadersAndAuthorizationMatchOwnS3()
    {
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.OK, """{"active":true,"neighbors":[]}"""));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var result = await client.StatusAsync("e1", Secrets, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();

        var captured = handler.Last!;
        captured.Request.Method.Should().Be(HttpMethod.Get);
        captured.Request.RequestUri!.ToString().Should().Be("http://e1:9000/admin/replication/status");
        Header(captured, "x-amz-date").Should().Be("20261220T120000Z");
        var payload = HexSha256([]);
        Header(captured, "x-amz-content-sha256").Should().Be(payload);
        var canonical = CanonicalRequest("GET", "/admin/replication/status", string.Empty,
            [("host", "e1:9000"), ("x-amz-content-sha256", payload), ("x-amz-date", "20261220T120000Z")], payload);
        Header(captured, "Authorization").Should().Be(
            $"AWS4-HMAC-SHA256 Credential={Secrets.RootUser}/20261220/us-east-1/s3/aws4_request, " +
            $"SignedHeaders=host;x-amz-content-sha256;x-amz-date, " +
            $"Signature={SigV4Signature(Secrets.RootPassword, canonical, FixedDate)}");
    }

    [Fact]
    public async Task PeerSign_OrchestratorCertificateAndAuthorizationHeaders()
    {
        var (ca, orchestrator, cert) = NewPki();
        var (issuedWest, _) = OwnS3PeerPki.IssueServer("west1",
            new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem), ca.CaPrivateKeyPem, FixedDate);
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.Accepted));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var result = await client.ReplaceDenylistAsync("e1", [new DenyReplaceEntry("west1", issuedWest.PublicKeyPem)],
            orchestrator, ca, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();

        var captured = handler.Last!;
        captured.Request.Method.Should().Be(HttpMethod.Put);
        captured.Request.RequestUri!.ToString().Should().Be("http://e1:9000/replication/denylist");
        var certJson = Encoding.UTF8.GetString(Convert.FromBase64String(Header(captured, "X-OwnS3-Peer-Certificate")));
        OwnS3PeerPki.PeerCertificate.FromJson(certJson).Should().Be(cert);
        Header(captured, "x-owns3-peer-date").Should().Be("20261220T120000Z");
        Header(captured, "x-owns3-peer-content-sha256").Should().Be(HexSha256(captured.Body));
        using var body = JsonDocument.Parse(captured.Body);
        body.RootElement.GetProperty("entries")[0].GetProperty("name").GetString().Should().Be("west1");
        body.RootElement.GetProperty("entries")[0].GetProperty("publicKeyPem").GetString()
            .Should().Be(issuedWest.PublicKeyPem);
        VerifyPeerSignature(captured, cert).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Status_ParsesNeighborsAndDeliveryLag()
    {
        const string json = """
        {"active":true,"neighbors":[{"name":"e2","online":true,"acceptedSeqNo":42,"queueDepth":3,
        "deliveryLagSeconds":1.5,"fetchQueueDepth":2,"fetchLagSeconds":7.25,"fetchPaused":false,
        "reconcileRunning":true,"reconcilePosition":17}]}
        """;
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.OK, json));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var status = (await client.StatusAsync("e1", Secrets, TestContext.Current.CancellationToken)).Throw().Value;
        status.Active.Should().BeTrue();
        status.Neighbors.Should().ContainSingle();
        var neighbor = status.Neighbors[0];
        neighbor.Name.Should().Be("e2");
        neighbor.Online.Should().BeTrue();
        neighbor.AcceptedSeqNo.Should().Be(42);
        neighbor.QueueDepth.Should().Be(3);
        neighbor.DeliveryLagSeconds.Should().Be(1.5);
        neighbor.FetchQueueDepth.Should().Be(2);
        neighbor.FetchLagSeconds.Should().Be(7.25);
        neighbor.ReconcileRunning.Should().BeTrue();
        neighbor.ReconcilePosition.Should().Be(17);

        var truncated = new StubHandler((_, _) => Reply(HttpStatusCode.OK, """{"active":false}"""));
        var empty = (await new OwnS3AdminClient(new HttpClient(truncated), FixedEnv)
            .StatusAsync("e1", Secrets, TestContext.Current.CancellationToken)).Throw().Value;
        empty.Neighbors.Should().NotBeNull().And.BeEmpty();

        var nullList = new StubHandler((_, _) => Reply(HttpStatusCode.OK, """{"active":false,"neighbors":null}"""));
        var normalized = (await new OwnS3AdminClient(new HttpClient(nullList), FixedEnv)
            .StatusAsync("e1", Secrets, TestContext.Current.CancellationToken)).Throw().Value;
        normalized.Neighbors.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public async Task Join_PostsEndpointToDns9000()
    {
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.OK, """{"joined":true,"peer":"e2"}"""));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var result = await client.JoinAsync("e2", "http://e2:9000", Secrets, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();

        var captured = handler.Last!;
        captured.Request.Method.Should().Be(HttpMethod.Post);
        captured.Request.RequestUri!.ToString().Should().Be("http://e2:9000/admin/replication/join");
        Encoding.UTF8.GetString(captured.Body).Should().Be("""{"endpoint":"http://e2:9000"}""");
        Header(captured, "Authorization").Should().Contain("AWS4-HMAC-SHA256")
            .And.Contain($"Credential={Secrets.RootUser}/");
    }

    [Fact]
    public async Task Join_409IsConflictAnd403IsTransient()
    {
        var conflictResponse = Reply(HttpStatusCode.Conflict, """{"error":"key conflict"}""");
        var handler = new StubHandler((_, _) => conflictResponse);
        var conflict = await new OwnS3AdminClient(new HttpClient(handler), FixedEnv)
            .JoinAsync("e2", "http://e2:9000", Secrets, TestContext.Current.CancellationToken);
        conflict.IsSuccess.Should().BeFalse();
        var conflictError = conflict.Error.Should().BeOfType<OwnS3AdminException>().Subject;
        conflictError.StatusCode.Should().Be(HttpStatusCode.Conflict);
        conflictError.IsConflict.Should().BeTrue();
        conflictError.IsTransient.Should().BeFalse();
        conflictError.Message.Should().NotContain(Secrets.RootPassword);
        // Не-2xx ответ освобождается даже при transient-ретраях.
        var readDisposed = () => conflictResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        readDisposed.Should().Throw<ObjectDisposedException>();

        var forbiddenHandler = new StubHandler((_, _) => Reply(HttpStatusCode.Forbidden));
        var forbidden = await new OwnS3AdminClient(new HttpClient(forbiddenHandler), FixedEnv)
            .JoinAsync("e2", "http://e2:9000", Secrets, TestContext.Current.CancellationToken);
        var forbiddenError = forbidden.Error.Should().BeOfType<OwnS3AdminException>().Subject;
        forbiddenError.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        forbiddenError.IsTransient.Should().BeTrue();
        forbiddenError.IsConflict.Should().BeFalse();

        var gatewayHandler = new StubHandler((_, _) => Reply(HttpStatusCode.BadGateway));
        var gateway = await new OwnS3AdminClient(new HttpClient(gatewayHandler), FixedEnv)
            .JoinAsync("e2", "http://e2:9000", Secrets, TestContext.Current.CancellationToken);
        gateway.Error.Should().BeOfType<OwnS3AdminException>().Which.IsTransient.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteTarget_UsesEscapedNameAndAccepts202()
    {
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.Accepted));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var result = await client.DeleteTargetAsync("e1", "e2/a b", Secrets, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        var captured = handler.Last!;
        captured.Request.Method.Should().Be(HttpMethod.Delete);
        captured.Request.RequestUri!.AbsolutePath.Should().Be("/admin/replication/targets/e2%2Fa%20b");
        var canonical = CanonicalRequest("DELETE", captured.Request.RequestUri!.AbsolutePath, string.Empty,
            [("host", "e1:9000"), ("x-amz-content-sha256", HexSha256([])), ("x-amz-date", "20261220T120000Z")],
            HexSha256([]));
        Header(captured, "Authorization").Should().Contain(
            SigV4Signature(Secrets.RootPassword, canonical, FixedDate));

        var missingHandler = new StubHandler((_, _) => Reply(HttpStatusCode.NotFound));
        var missing = await new OwnS3AdminClient(new HttpClient(missingHandler), FixedEnv)
            .DeleteTargetAsync("e1", "e2", Secrets, TestContext.Current.CancellationToken);
        var error = missing.Error.Should().BeOfType<OwnS3AdminException>().Subject;
        error.IsNotFound.Should().BeTrue();
        error.IsTransient.Should().BeFalse();
    }

    [Fact]
    public async Task Denylist_PutsEntriesWithOrchestratorSignature()
    {
        var (ca, orchestrator, cert) = NewPki();
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.Accepted));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var result = await client.ReplaceDenylistAsync("e1", [], orchestrator, ca,
            TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();

        var captured = handler.Last!;
        Encoding.UTF8.GetString(captured.Body).Should().Be("""{"entries":[]}""");
        var certJson = Encoding.UTF8.GetString(Convert.FromBase64String(Header(captured, "X-OwnS3-Peer-Certificate")));
        OwnS3PeerPki.PeerCertificate.FromJson(certJson).Name.Should().Be("orchestrator");
        VerifyPeerSignature(captured, cert).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Denylist_403And502AreTransient()
    {
        var (ca, orchestrator, _) = NewPki();
        foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.BadGateway })
        {
            var handler = new StubHandler((_, _) => Reply(status));
            var result = await new OwnS3AdminClient(new HttpClient(handler), FixedEnv)
                .ReplaceDenylistAsync("e1", [new DenyReplaceEntry("west1", ca.PublicKeyPem)],
                    orchestrator, ca, TestContext.Current.CancellationToken);
            var error = result.Error.Should().BeOfType<OwnS3AdminException>().Subject;
            error.StatusCode.Should().Be(status);
            error.IsTransient.Should().BeTrue();
            error.Message.Should().NotContain("BEGIN PUBLIC KEY").And.NotContain(orchestrator.PrivateKeyPem);
        }
    }

    [Fact]
    public async Task Probe_ParsesReachableAndRtt()
    {
        const string json = """
        {"active":true,"targets":[{"name":"e2","reachable":true,"rttMs":12},
        {"name":"e3","reachable":false}]}
        """;
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.OK, json));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var report = (await client.ProbeAsync("e1", Secrets, TestContext.Current.CancellationToken)).Throw().Value;
        handler.Last!.Request.Method.Should().Be(HttpMethod.Post);
        handler.Last!.Request.RequestUri!.ToString().Should().Be("http://e1:9000/admin/replication/probe");
        report.Active.Should().BeTrue();
        report.Targets.Should().HaveCount(2);
        report.Targets[0].Name.Should().Be("e2");
        report.Targets[0].Reachable.Should().BeTrue();
        report.Targets[0].RttMs.Should().Be(12);
        report.Targets[1].Name.Should().Be("e3");
        report.Targets[1].Reachable.Should().BeFalse();
        report.Targets[1].RttMs.Should().BeNull();

        var truncated = new StubHandler((_, _) => Reply(HttpStatusCode.OK, """{"active":false}"""));
        var empty = (await new OwnS3AdminClient(new HttpClient(truncated), FixedEnv)
            .ProbeAsync("e1", Secrets, TestContext.Current.CancellationToken)).Throw().Value;
        empty.Targets.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public async Task SyncReport_ParsesHashAndPagination()
    {
        const string json = """
        {"bucket":"demo-bucket","count":1000,"aggregateHash":"deadbeef",
        "nextMarker":"key-999","firstKey":"key-001","firstModTime":100,
        "lastKey":"key-999","lastModTime":200}
        """;
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.OK, json));
        var client = new OwnS3AdminClient(new HttpClient(handler), FixedEnv);

        var page = (await client.SyncReportAsync("e1", "demo-bucket", "key-000", Secrets,
            TestContext.Current.CancellationToken)).Throw().Value;
        var captured = handler.Last!;
        captured.Request.RequestUri!.ToString().Should().Be(
            "http://e1:9000/admin/replication/sync-report?bucket=demo-bucket&marker=key-000");
        page.Count.Should().Be(1000);
        page.AggregateHash.Should().Be("deadbeef");
        page.NextMarker.Should().Be("key-999");
        page.FirstKey.Should().Be("key-001");
        page.FirstModTime.Should().Be(100);
        page.LastKey.Should().Be("key-999");
        page.LastModTime.Should().Be(200);
        var canonical = CanonicalRequest("GET", "/admin/replication/sync-report",
            CanonicalQuery(("bucket", "demo-bucket"), ("marker", "key-000")),
            [("host", "e1:9000"), ("x-amz-content-sha256", HexSha256([])), ("x-amz-date", "20261220T120000Z")],
            HexSha256([]));
        Header(captured, "Authorization").Should().Contain(
            SigV4Signature(Secrets.RootPassword, canonical, FixedDate));

        var lastHandler = new StubHandler((_, _) => Reply(HttpStatusCode.OK,
            """{"bucket":"demo-bucket","count":0,"aggregateHash":"0"}"""));
        var last = (await new OwnS3AdminClient(new HttpClient(lastHandler), FixedEnv)
            .SyncReportAsync("e1", "demo-bucket", null, Secrets, TestContext.Current.CancellationToken))
            .Throw().Value;
        lastHandler.Last!.Request.RequestUri!.ToString().Should().Be(
            "http://e1:9000/admin/replication/sync-report?bucket=demo-bucket&marker=");
        last.NextMarker.Should().BeNull();
        last.Count.Should().Be(0);
    }
}
