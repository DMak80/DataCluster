using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Запись тела PUT /replication/denylist (../OwnS3/arch/owns3/07 §2/§6):
// publicKeyPem берётся из nodes/<I>/pki, а не из denylist кластера.
public sealed record DenyReplaceEntry(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("publicKeyPem")] string PublicKeyPem);

// Ответ GET /admin/replication/status (../OwnS3/arch/owns3/07 §10).
public sealed record ReplicationNeighbor(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("online")] bool Online = false,
    [property: JsonPropertyName("acceptedSeqNo")] long AcceptedSeqNo = 0,
    [property: JsonPropertyName("queueDepth")] long QueueDepth = 0,
    [property: JsonPropertyName("deliveryLagSeconds")] double DeliveryLagSeconds = 0,
    [property: JsonPropertyName("fetchQueueDepth")] long FetchQueueDepth = 0,
    [property: JsonPropertyName("fetchLagSeconds")] double FetchLagSeconds = 0,
    [property: JsonPropertyName("fetchPaused")] bool FetchPaused = false,
    [property: JsonPropertyName("reconcileRunning")] bool ReconcileRunning = false,
    [property: JsonPropertyName("reconcilePosition")] long ReconcilePosition = 0);

public sealed record ReplicationStatus
{
    public ReplicationStatus(bool active, IReadOnlyList<ReplicationNeighbor>? neighbors = null)
    {
        Active = active;
        Neighbors = neighbors ?? [];
    }

    [JsonPropertyName("active")]
    public bool Active { get; init; }

    [JsonPropertyName("neighbors")]
    public IReadOnlyList<ReplicationNeighbor> Neighbors { get; init; } = [];
}

// Ответ POST /admin/replication/probe (../OwnS3/arch/owns3/07 §2).
public sealed record ProbeTarget(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("reachable")] bool Reachable,
    [property: JsonPropertyName("rttMs")] long? RttMs = null);

public sealed record ProbeReport
{
    public ProbeReport(bool active, IReadOnlyList<ProbeTarget>? targets = null)
    {
        Active = active;
        Targets = targets ?? [];
    }

    [JsonPropertyName("active")]
    public bool Active { get; init; }

    [JsonPropertyName("targets")]
    public IReadOnlyList<ProbeTarget> Targets { get; init; } = [];
}

// Страница GET /admin/replication/sync-report (../OwnS3/arch/owns3/07 §10).
public sealed record SyncReportPage(
    [property: JsonPropertyName("count")] long Count,
    [property: JsonPropertyName("aggregateHash")] string? AggregateHash = null,
    [property: JsonPropertyName("nextMarker")] string? NextMarker = null,
    [property: JsonPropertyName("firstKey")] string? FirstKey = null,
    [property: JsonPropertyName("firstModTime")] long FirstModTime = 0,
    [property: JsonPropertyName("lastKey")] string? LastKey = null,
    [property: JsonPropertyName("lastModTime")] long LastModTime = 0);

public sealed record BucketEntry(string Key, long ModTimeUnixMs, long Size);

// Диагностика админ-грани ownS3: только метод, путь и HTTP-код. Тело ответа,
// заголовки подписи, PEM и креды в исключение не попадают.
public sealed class OwnS3AdminException : Exception
{
    public OwnS3AdminException(HttpMethod method, string path, HttpStatusCode? statusCode, string? reason = null)
        : base($"ownS3 admin {method.Method} {path} failed: " +
               (statusCode is not null ? ((int)statusCode).ToString(CultureInfo.InvariantCulture) : reason ?? "transport"))
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode? StatusCode { get; }
    public bool IsConflict => StatusCode == HttpStatusCode.Conflict;
    public bool IsNotFound => StatusCode == HttpStatusCode.NotFound;
    public bool IsTransient => StatusCode is null
        or HttpStatusCode.Forbidden or HttpStatusCode.BadGateway
        or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
        or HttpStatusCode.TooManyRequests;
}

// Клиент админ-грани ownS3 (arch/s3worker/05-mesh-governance.md §2–§3,
// ../OwnS3/arch/owns3/07 §2/§6/§10, ../OwnS3/arch/owns3/03 §1).
// Адреса — только http://<dns>:9000 внутри единой docker-сети контура.
// SigV4 root-кредом из ClusterSecrets; PUT /replication/denylist — подпись
// OWNS3-PEER-ECC-P256-SHA256 сертификатом оркестратора (pki/orchestrator).
public interface IOwnS3AdminClient
{
    Task<Result<ReplicationStatus>> StatusAsync(string dns, ClusterSecrets secrets, CancellationToken ct = default);

    Task<Result> JoinAsync(string dns, string endpoint, ClusterSecrets secrets, CancellationToken ct = default);

    Task<Result> DeleteTargetAsync(string dns, string targetName, ClusterSecrets secrets, CancellationToken ct = default);

    Task<Result> ReplaceDenylistAsync(
        string dns, IReadOnlyList<DenyReplaceEntry> entries,
        ClusterIssuedPki orchestrator, ClusterCaMaterial ca, CancellationToken ct = default);

    Task<Result<ProbeReport>> ProbeAsync(string dns, ClusterSecrets secrets, CancellationToken ct = default);

    Task<Result<SyncReportPage>> SyncReportAsync(
        string dns, string bucket, string? marker, ClusterSecrets secrets, CancellationToken ct = default);

    Task<Result<IReadOnlyList<BucketEntry>>> ListBucketEntriesAsync(
        string dns, string bucket, ClusterSecrets secrets, CancellationToken ct = default);
}

public sealed class OwnS3AdminClient(HttpClient? http = null, Func<string, string?>? getenv = null)
    : IOwnS3AdminClient
{
    private const string Region = "us-east-1";
    private const string Service = "s3";
    private const string SigV4Algorithm = "AWS4-HMAC-SHA256";
    private const string PeerAlgorithm = "OWNS3-PEER-ECC-P256-SHA256";
    private const string PeerSignedHeaders = "host;x-owns3-peer-date;x-owns3-peer-content-sha256";
    private const string FixedClockEnv = "S3WORKER_OWNS3_ADMIN__FIXEDUTC";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http = http ?? new HttpClient();
    private readonly Func<string, string?> _getenv = getenv ?? Environment.GetEnvironmentVariable;

    // Фиксированные часы в тестовом env; в проде переменная не задана.
    private DateTimeOffset Now()
    {
        var fixedUtc = _getenv(FixedClockEnv);
        return DateTimeOffset.TryParse(fixedUtc, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            ? at
            : DateTimeOffset.UtcNow;
    }

    public async Task<Result<ReplicationStatus>> StatusAsync(
        string dns, ClusterSecrets secrets, CancellationToken ct = default)
    {
        var response = await SendSignedAsync(HttpMethod.Get, dns, "/admin/replication/status", [], secrets, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccess)
            return Result<ReplicationStatus>.Failed(response.Error!);
        return await ParseJsonAsync<ReplicationStatus>(response.Value).ConfigureAwait(false);
    }

    public async Task<Result> JoinAsync(
        string dns, string endpoint, ClusterSecrets secrets, CancellationToken ct = default)
    {
        var body = Encoding.UTF8.GetBytes(DomainJson.Canonical(new { endpoint }));
        var response = await SendSignedAsync(HttpMethod.Post, dns, "/admin/replication/join", body, secrets, ct)
            .ConfigureAwait(false);
        response.Value?.Dispose();
        return response.IsSuccess ? Result.Success() : Result.Failed(response.Error!);
    }

    public async Task<Result> DeleteTargetAsync(
        string dns, string targetName, ClusterSecrets secrets, CancellationToken ct = default)
    {
        var path = $"/admin/replication/targets/{Uri.EscapeDataString(targetName)}";
        var response = await SendSignedAsync(HttpMethod.Delete, dns, path, [], secrets, ct).ConfigureAwait(false);
        response.Value?.Dispose();
        return response.IsSuccess ? Result.Success() : Result.Failed(response.Error!);
    }

    public async Task<Result> ReplaceDenylistAsync(
        string dns, IReadOnlyList<DenyReplaceEntry> entries,
        ClusterIssuedPki orchestrator, ClusterCaMaterial ca, CancellationToken ct = default)
    {
        if (entries is null || orchestrator is null || ca is null)
            return Fail("denylist replace arguments are missing");
        if (string.IsNullOrWhiteSpace(dns) || Uri.CheckHostName(dns) == UriHostNameType.Unknown)
            return Fail("invalid ownS3 instance dns");

        OwnS3PeerPki.PeerCertificate cert;
        try
        {
            cert = OwnS3PeerPki.PeerCertificate.FromJson(orchestrator.CertificateJson);
        }
        catch (Exception)
        {
            return Fail("orchestrator peer certificate is invalid");
        }
        var trust = new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem);
        if (!OwnS3PeerPki.Verify(cert, trust, Now()))
            return Fail("orchestrator peer certificate is not trusted by cluster CA");
        if (!OwnS3PeerPki.KeyPairsMatch(cert.PublicKeyPem, orchestrator.PrivateKeyPem))
            return Fail("orchestrator peer private key does not match certificate");

        var body = Encoding.UTF8.GetBytes(DomainJson.Canonical(new DenyReplaceBody(entries)));
        var response = await SendPeerSignedAsync(HttpMethod.Put, dns, "/replication/denylist", body,
            cert, orchestrator.PrivateKeyPem, ct).ConfigureAwait(false);
        response.Value?.Dispose();
        return response.IsSuccess ? Result.Success() : Result.Failed(response.Error!);
    }

    public async Task<Result<ProbeReport>> ProbeAsync(
        string dns, ClusterSecrets secrets, CancellationToken ct = default)
    {
        var response = await SendSignedAsync(HttpMethod.Post, dns, "/admin/replication/probe", [], secrets, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccess)
            return Result<ProbeReport>.Failed(response.Error!);
        return await ParseJsonAsync<ProbeReport>(response.Value).ConfigureAwait(false);
    }

    public async Task<Result<SyncReportPage>> SyncReportAsync(
        string dns, string bucket, string? marker, ClusterSecrets secrets, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bucket))
            return Fail<SyncReportPage>("sync-report bucket is required");
        var query = $"?bucket={EncodeValue(bucket)}&marker={EncodeValue(marker ?? string.Empty)}";
        var response = await SendSignedAsync(HttpMethod.Get, dns, "/admin/replication/sync-report" + query,
            [], secrets, ct).ConfigureAwait(false);
        if (!response.IsSuccess)
            return Result<SyncReportPage>.Failed(response.Error!);
        return await ParseJsonAsync<SyncReportPage>(response.Value).ConfigureAwait(false);
    }

    // Постраничный ListObjectsV2 (../OwnS3/arch/owns3/07 §10, F3): ключ,
    // время модификации в мс и размер для расхождения свёрток.
    public async Task<Result<IReadOnlyList<BucketEntry>>> ListBucketEntriesAsync(
        string dns, string bucket, ClusterSecrets secrets, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dns) || Uri.CheckHostName(dns) == UriHostNameType.Unknown
            || string.IsNullOrWhiteSpace(bucket) || !IsRootPresent(secrets))
            return Fail<IReadOnlyList<BucketEntry>>("list bucket entries arguments are invalid");

        var endpoint = $"http://{dns}:{DockerNodeGateway.S3Port}";
        var config = new AmazonS3Config
        {
            ServiceURL = endpoint,
            ForcePathStyle = true,
            Timeout = RequestTimeout,
            MaxErrorRetry = 0,
        };
        using var client = new AmazonS3Client(
            new BasicAWSCredentials(secrets.RootUser, secrets.RootPassword), config);
        var entries = new List<BucketEntry>();
        string? marker = null;
        string? continuationToken = null;
        try
        {
            while (true)
            {
                var listRequest = new ListObjectsV2Request
                {
                    BucketName = bucket,
                    StartAfter = marker,
                    MaxKeys = 1000,
                };
                if (!string.IsNullOrEmpty(continuationToken))
                    listRequest.ContinuationToken = continuationToken;
                var page = await client.ListObjectsV2Async(listRequest, ct).ConfigureAwait(false);
                foreach (var item in page.S3Objects)
                {
                    entries.Add(new BucketEntry(
                        item.Key,
                        new DateTimeOffset(item.LastModified.ToUniversalTime()).ToUnixTimeMilliseconds(),
                        item.Size));
                }
                if (!page.IsTruncated)
                    break;
                continuationToken = page.NextContinuationToken;
                if (!string.IsNullOrEmpty(continuationToken))
                    continue;
                var next = entries.Count > 0 ? entries[^1].Key : null;
                if (string.IsNullOrEmpty(next) || string.Equals(next, marker, StringComparison.Ordinal))
                    break;
                marker = next;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            // В диагностику — только код/тип ошибки, без кредов и содержимого ответа.
            var code = e is AmazonS3Exception s3 && !string.IsNullOrWhiteSpace(s3.ErrorCode)
                ? s3.ErrorCode
                : e.GetType().Name;
            return Fail<IReadOnlyList<BucketEntry>>($"S3 ListObjectsV2 on {endpoint} failed: {code}");
        }
        return Result<IReadOnlyList<BucketEntry>>.Success(entries);
    }

    private async Task<Result<HttpResponseMessage>> SendSignedAsync(
        HttpMethod method, string dns, string pathAndQuery, byte[] body,
        ClusterSecrets secrets, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dns) || Uri.CheckHostName(dns) == UriHostNameType.Unknown)
            return FailedHttp<HttpResponseMessage>(method, pathAndQuery, null, "invalid ownS3 instance dns");
        if (!IsRootPresent(secrets))
            return FailedHttp<HttpResponseMessage>(method, pathAndQuery, null, "root credentials are missing");

        var url = $"http://{dns}:{DockerNodeGateway.S3Port}{pathAndQuery}";
        var host = $"{dns}:{DockerNodeGateway.S3Port}";
        var (path, rawQuery) = SplitPathQuery(pathAndQuery);
        var payloadHex = HexSha256(body);
        var amzDate = AmzDateOf(Now());
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalHeaders = CanonicalHeaders(
            ("host", host), ("x-amz-content-sha256", payloadHex), ("x-amz-date", amzDate));
        var canonical = $"{method.Method.ToUpperInvariant()}\n{EncodePath(path)}\n" +
                        $"{EncodeQuery(ParseQuery(rawQuery))}\n{canonicalHeaders}\n{signedHeaders}\n{payloadHex}";
        var scope = $"{amzDate[..8]}/{Region}/{Service}/aws4_request";
        var toSign = $"{SigV4Algorithm}\n{amzDate}\n{scope}\n{HexSha256(Encoding.UTF8.GetBytes(canonical))}";
        var signature = Convert.ToHexString(
            Hmac(SigningKey(secrets.RootPassword, amzDate), Encoding.UTF8.GetBytes(toSign)))
            .ToLowerInvariant();

        using var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Host", host);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHex);
        request.Headers.TryAddWithoutValidation("Authorization",
            $"{SigV4Algorithm} Credential={secrets.RootUser}/{scope}, " +
            $"SignedHeaders={signedHeaders}, Signature={signature}");
        if (body.Length > 0)
            request.Content = new ByteArrayContent(body);
        return await ExecuteAsync(request, method, pathAndQuery, ct).ConfigureAwait(false);
    }

    private async Task<Result<HttpResponseMessage>> SendPeerSignedAsync(
        HttpMethod method, string dns, string pathAndQuery, byte[] body,
        OwnS3PeerPki.PeerCertificate cert, string privatePem, CancellationToken ct)
    {
        var url = $"http://{dns}:{DockerNodeGateway.S3Port}{pathAndQuery}";
        var host = $"{dns}:{DockerNodeGateway.S3Port}";
        var (path, rawQuery) = SplitPathQuery(pathAndQuery);
        var peerDate = AmzDateOf(Now());
        var payloadHex = HexSha256(body);
        var canonical = $"{method.Method.ToUpperInvariant()}\n{EncodePath(path)}\n" +
                        $"{EncodeQuery(ParseQuery(rawQuery))}\n" +
                        CanonicalHeaders(
                            ("host", host), ("x-owns3-peer-date", peerDate),
                            ("x-owns3-peer-content-sha256", payloadHex)) +
                        $"\nhost;x-owns3-peer-content-sha256;x-owns3-peer-date\n{payloadHex}";
        var toSign = $"{PeerAlgorithm}\n{peerDate}\n{HexSha256(Encoding.UTF8.GetBytes(canonical))}";
        using var key = ECDsa.Create();
        key.ImportFromPem(privatePem);
        var signature = Convert.ToBase64String(key.SignData(Encoding.UTF8.GetBytes(toSign),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        using var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Host", host);
        request.Headers.TryAddWithoutValidation("X-OwnS3-Peer-Certificate",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(cert.ToJson())));
        request.Headers.TryAddWithoutValidation("x-owns3-peer-date", peerDate);
        request.Headers.TryAddWithoutValidation("x-owns3-peer-content-sha256", payloadHex);
        // PeerRequestVerifier.Parse требует ровно этот порядок SignedHeaders.
        request.Headers.TryAddWithoutValidation("Authorization",
            $"{PeerAlgorithm} Credential={cert.Name}, SignedHeaders={PeerSignedHeaders}, Signature={signature}");
        if (body.Length > 0)
            request.Content = new ByteArrayContent(body);
        return await ExecuteAsync(request, method, pathAndQuery, ct).ConfigureAwait(false);
    }

    private async Task<Result<HttpResponseMessage>> ExecuteAsync(
        HttpRequestMessage request, HttpMethod method, string pathAndQuery, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return Result<HttpResponseMessage>.Success(response);
            var status = response.StatusCode;
            // Не-2xx ответ обязательно освобождается: ретраи transient-отказов не копят ответы.
            response.Dispose();
            return FailedHttp<HttpResponseMessage>(method, pathAndQuery, status);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or TaskCanceledException)
        {
            // Таймаут/сетевой отказ — transient-ошибка без текста исключения.
            return FailedHttp<HttpResponseMessage>(method, pathAndQuery, null, e.GetType().Name);
        }
    }

    private static async Task<Result<T>> ParseJsonAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                var parsed = await JsonSerializer.DeserializeAsync<T>(stream, DomainJson.Options)
                    .ConfigureAwait(false);
                // Урезанный JSON 200 (отсутствие или явный null списка) не должен давать null-коллекцию.
                if (parsed is ReplicationStatus status && status.Neighbors is null)
                    parsed = (T)(object)(status with { Neighbors = [] });
                else if (parsed is ProbeReport report && report.Targets is null)
                    parsed = (T)(object)(report with { Targets = [] });
                return parsed is null
                    ? Fail<T>("empty ownS3 admin response")
                    : Result<T>.Success(parsed);
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return Fail<T>("malformed ownS3 admin response");
            }
        }
    }

    private static bool IsRootPresent(ClusterSecrets? secrets)
        => secrets is not null && !string.IsNullOrWhiteSpace(secrets.RootUser)
           && !string.IsNullOrWhiteSpace(secrets.RootPassword);

    private static Result<T> Fail<T>(string message) => Result<T>.Failed(new ApplicationException(message));

    private static Result Fail(string message) => Result.Failed(new ApplicationException(message));

    private static Result<T> FailedHttp<T>(HttpMethod method, string path, HttpStatusCode? status, string? reason = null)
        => Result<T>.Failed(new OwnS3AdminException(method, path, status, reason));

    private static (string Path, string Query) SplitPathQuery(string pathAndQuery)
    {
        var q = pathAndQuery.IndexOf('?');
        return q < 0 ? (pathAndQuery, string.Empty) : (pathAndQuery[..q], pathAndQuery[(q + 1)..]);
    }

    private static string AmzDateOf(DateTimeOffset at) =>
        at.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static byte[] SigningKey(string secret, string amzDate)
    {
        var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), Encoding.UTF8.GetBytes(amzDate[..8]));
        key = Hmac(key, Encoding.UTF8.GetBytes(Region));
        key = Hmac(key, Encoding.UTF8.GetBytes(Service));
        return Hmac(key, Encoding.UTF8.GetBytes("aws4_request"));
    }

    private static byte[] Hmac(byte[] key, byte[] data) => HMACSHA256.HashData(key, data);

    private static string HexSha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string TrimAll(string value) => string.Join(" ",
        value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string CanonicalHeaders(params (string Name, string Value)[] headers)
    {
        var sb = new StringBuilder();
        foreach (var (name, value) in headers
            .Select(h => (Name: h.Name.ToLowerInvariant(), Value: TrimAll(h.Value)))
            .OrderBy(h => h.Name, StringComparer.Ordinal))
        {
            sb.Append(name).Append(':').Append(value).Append('\n');
        }
        return sb.ToString();
    }

    // Form-декод сырой query → сортировка пар до кодирования → RFC 3986
    // (OwnS3.Protocol/Auth/CanonicalRequestBuilder.cs, arch/owns3/03 §1).
    private static IEnumerable<(string Name, string Value)> ParseQuery(string rawQuery)
    {
        if (string.IsNullOrEmpty(rawQuery))
            yield break;
        foreach (var pair in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var name = eq < 0 ? pair : pair[..eq];
            var value = eq < 0 ? string.Empty : pair[(eq + 1)..];
            yield return (FormDecode(name), FormDecode(value));
        }
    }

    private static string FormDecode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    private static string EncodeQuery(IEnumerable<(string Name, string Value)> pairs) => string.Join("&", pairs
        .OrderBy(p => p.Name, StringComparer.Ordinal)
        .ThenBy(p => p.Value, StringComparer.Ordinal)
        .Select(p => $"{EncodeValue(p.Name)}={EncodeValue(p.Value)}"));

    private static string EncodePath(string rawPath)
    {
        var sb = new StringBuilder(rawPath.Length + 16);
        for (var i = 0; i < rawPath.Length;)
        {
            var c = rawPath[i];
            if (IsUnreserved(c) || c == '/')
            {
                sb.Append(c);
                i++;
            }
            else if (c == '%' && i + 2 < rawPath.Length && IsHex(rawPath[i + 1]) && IsHex(rawPath[i + 2]))
            {
                sb.Append(rawPath, i, 3);
                i += 3;
            }
            else
            {
                AppendPercentEncoded(sb, c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static string EncodeValue(string value)
    {
        var sb = new StringBuilder(value.Length + 16);
        foreach (var c in value)
            AppendPercentEncoded(sb, c);
        return sb.ToString();
    }

    private static void AppendPercentEncoded(StringBuilder sb, char c)
    {
        if (IsUnreserved(c))
        {
            sb.Append(c);
            return;
        }
        if (c <= 0x7F)
        {
            sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            return;
        }
        foreach (var b in Encoding.UTF8.GetBytes(c.ToString()))
            sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
    }

    private static bool IsUnreserved(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
            or '-' or '.' or '_' or '~';

    private static bool IsHex(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private sealed record DenyReplaceBody(IReadOnlyList<DenyReplaceEntry> Entries);
}
