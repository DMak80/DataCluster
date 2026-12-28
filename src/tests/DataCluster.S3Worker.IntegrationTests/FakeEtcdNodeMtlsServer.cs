using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Tls;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.S3Worker.IntegrationTests;

public sealed record FakeHeartbeat(string Instance, string Address, bool LeaderClaim, long Unix);

/// <summary>
/// In-process HTTPS-агент EtcdNode для канала 3: динамический порт Kestrel,
/// mTLS по CA контура (ClientCertificateMode.AllowCertificate + проверка цепочки
/// в ClientCertificateValidation), открытый /api/discovery/nodes и 5 маршрутов
/// /api/s3worker/* с проверкой CN s3worker в обработчиках.
/// </summary>
public sealed class FakeEtcdNodeMtlsServer : IAsyncDisposable
{
    private sealed class State(
        X509Certificate2 serverCert, X509Certificate2 ca,
        string workerServerCertPem, string workerServerKeyPem, string workerCaPem,
        string expectedInstance)
    {
        public readonly X509Certificate2 ServerCert = serverCert;
        public readonly X509Certificate2 Ca = ca;
        public readonly string WorkerServerCertPem = workerServerCertPem;
        public readonly string WorkerServerKeyPem = workerServerKeyPem;
        public readonly string WorkerCaPem = workerCaPem;
        public readonly string ExpectedInstance = expectedInstance;
        public readonly ConcurrentDictionary<string, (string ValueB64, ulong ModRevision, ulong Version)> Settings =
            new(StringComparer.Ordinal);
        public readonly object Sync = new();
        public readonly List<FakeHeartbeat> Heartbeats = [];
        public readonly List<string> ServerCertInstances = [];
        public readonly List<(string Key, string ValueB64)> WriteHistory = [];
        public ulong Revision;
        public int DiscoveryCalls;
        public int SettingsWrites;
        public int SettingsReads;
        public int SettingsDeletes;
        public int DeniedCalls;
        public bool RejectAllWrites;
        public string? RejectWritePrefix;
        public string? PauseReadPrefix;
        public TaskCompletionSource? PauseReadGate;
        public bool PauseEngaged;
    }

    private readonly WebApplication _app;
    private readonly State _state;

    private FakeEtcdNodeMtlsServer(WebApplication app, State state, string fakeUrl, string localUrl, int port)
    {
        _app = app;
        _state = state;
        FakeUrl = fakeUrl;
        LocalUrl = localUrl;
        Port = port;
    }

    /// <summary>Адрес, который воркер видит внутри docker-сети.</summary>
    public string FakeUrl { get; }

    /// <summary>Адрес того же динамического порта с хоста (для проверок харнесса).</summary>
    public string LocalUrl { get; }

    public int Port { get; }

    public int DiscoveryCalls => Volatile.Read(ref _state.DiscoveryCalls);
    public int SettingsWrites => Volatile.Read(ref _state.SettingsWrites);
    public int SettingsReads => Volatile.Read(ref _state.SettingsReads);
    public int SettingsDeletes => Volatile.Read(ref _state.SettingsDeletes);
    public int DeniedCalls => Volatile.Read(ref _state.DeniedCalls);

    /// <summary>Фактические mod_revision и version ключа для проверок RMW.</summary>
    public (ulong ModRevision, ulong Version)? SettingMeta(string key)
    {
        lock (_state.Sync)
            return _state.Settings.TryGetValue(key, out var item)
                ? (item.ModRevision, item.Version)
                : null;
    }

    /// <summary>Монотонная ревизия домена (для проверок RMW).</summary>
    public ulong Revision
    {
        get { lock (_state.Sync) return _state.Revision; }
    }

    /// <summary>Засев ключа, записанного EtcdNode до старта воркера (имя бакета).</summary>
    public void SeedSetting(string key, string value)
    {
        lock (_state.Sync)
            _state.Settings[key] = (
                Convert.ToBase64String(Encoding.UTF8.GetBytes(value)), ++_state.Revision, 1);
    }

    /// <summary>Аварийное внедрение: отклонять все записи настроек кодом 503.</summary>
    public void SetRejectAllWrites(bool value)
    {
        lock (_state.Sync) _state.RejectAllWrites = value;
    }

    /// <summary>Аварийное внедрение: отклонять записи настроек по префиксу ключа кодом 503.</summary>
    public void SetRejectWritePrefix(string? prefix)
    {
        lock (_state.Sync) _state.RejectWritePrefix = prefix;
    }

    /// <summary>Однократная пауза чтения настроек из контейнера воркера (не с хоста),
    /// пересекающего префикс: для TO_REMOVE посреди A без блокировки тестового клиента.</summary>
    public void ArmPauseReadOnce(string prefix)
    {
        lock (_state.Sync)
        {
            _state.PauseReadPrefix = prefix;
            _state.PauseReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _state.PauseEngaged = false;
        }
    }

    public bool PauseEngaged
    {
        get { lock (_state.Sync) return _state.PauseEngaged; }
    }

    /// <summary>Снять паузу чтения; возвращает true, если пауза была поставлена.</summary>
    public bool ReleasePauseRead()
    {
        lock (_state.Sync)
        {
            var gate = _state.PauseReadGate;
            _state.PauseReadPrefix = null;
            _state.PauseReadGate = null;
            _state.PauseEngaged = false;
            if (gate is null) return false;
            gate.TrySetResult();
            return true;
        }
    }

    /// <summary>Все фазы журнала /s3worker/work/&lt;C&gt; в порядке записи (без опросной гонки).</summary>
    public IReadOnlyList<string> JournalPhases(string cluster)
    {
        var key = DataCluster.S3Worker.Core.ClusterClaims.WorkKey(cluster);
        lock (_state.Sync)
            return _state.WriteHistory
                .Where(item => item.Key == key)
                .Select(item =>
                {
                    try
                    {
                        var json = Encoding.UTF8.GetString(Convert.FromBase64String(item.ValueB64));
                        return DataCluster.S3Worker.Core.DomainValidation.TryParseWorkJournal(json).Value?.Phase ?? "";
                    }
                    catch (FormatException)
                    {
                        return "";
                    }
                })
                .Where(phase => phase.Length > 0)
                .ToArray();
    }

    public IReadOnlyList<FakeHeartbeat> Heartbeats
    {
        get { lock (_state.Sync) return _state.Heartbeats.ToArray(); }
    }

    public IReadOnlyList<string> ServerCertInstances
    {
        get { lock (_state.Sync) return _state.ServerCertInstances.ToArray(); }
    }

    public IReadOnlyDictionary<string, string> Settings
    {
        get => _state.Settings.ToDictionary(
            kv => kv.Key,
            kv => Encoding.UTF8.GetString(Convert.FromBase64String(kv.Value.ValueB64)),
            StringComparer.Ordinal);
    }

    public static async Task<FakeEtcdNodeMtlsServer> StartAsync(
        string serverCertPem, string serverKeyPem, string clientCaPem,
        string expectedInstance, string workerServerCertPem, string workerServerKeyPem, string workerCaPem)
    {
        var serverCert = TlsMaterial.LoadPemPair(serverCertPem, serverKeyPem);
        var ca = TlsMaterial.LoadPem(clientCaPem);
        var state = new State(
            serverCert, ca, workerServerCertPem, workerServerKeyPem, workerCaPem, expectedInstance);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.ListenAnyIP(0, listen => listen.UseHttps(https =>
            {
                https.ServerCertificate = serverCert;
                https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                https.ClientCertificateValidation = (certificate, _, _) =>
                    certificate is not null && TlsChain.ValidateChain(certificate, ca);
            })));

        var app = builder.Build();
        ConfigureRoutes(app, state);
        await app.StartAsync();

        var address = app.Urls.First();
        var port = new Uri(address).Port;
        if (port == 0)
            throw new ApplicationException($"fake EtcdNode Kestrel did not bind a dynamic port: '{address}'");
        return new FakeEtcdNodeMtlsServer(
            app, state, $"https://host.docker.internal:{port}", $"https://localhost:{port}", port);
    }

    private static void ConfigureRoutes(WebApplication app, State state)
    {
        // Открытый discovery (arch/etcdnode/07-api.md §3): seeded URL ведёт на
        // хостовый адрес динамического порта, доступный из контейнера.
        // Порт получается из фактического адреса Kestrel после StartAsync (без литералов).
        app.MapGet("/api/discovery/nodes", (HttpContext context) =>
        {
            Interlocked.Increment(ref state.DiscoveryCalls);
            var port = new Uri(app.Urls.First()).Port;
            return Results.Json(new[] { new { url = $"https://host.docker.internal:{port}", instance = "fake-etcd" } });
        });
        app.MapPost("/api/s3worker/server-cert", async (HttpContext context) =>
        {
            var denied = Guard(context, state);
            if (denied is not null) return denied;
            using var doc = await TryReadJsonAsync(context);
            if (doc is null) return Results.StatusCode(StatusCodes.Status400BadRequest);
            {
                string? instance;
                try { instance = doc.RootElement.GetProperty("instance").GetString(); }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException)
                {
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                }
                if (string.IsNullOrWhiteSpace(instance) || instance != state.ExpectedInstance)
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                lock (state.Sync) state.ServerCertInstances.Add(instance);
                return Results.Json(new
                {
                    cert_pem = state.WorkerServerCertPem,
                    key_pem = state.WorkerServerKeyPem,
                    ca_pem = state.WorkerCaPem,
                    updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                });
            }
        });
        app.MapPost("/api/s3worker/settings", async (HttpContext context) =>
        {
            var denied = Guard(context, state);
            if (denied is not null) return denied;
            Interlocked.Increment(ref state.SettingsWrites);
            using var doc = await TryReadJsonAsync(context);
            if (doc is null) return Results.StatusCode(StatusCodes.Status400BadRequest);
            {
                List<(string Key, string ValueB64)> items;
                try
                {
                    items = [.. doc.RootElement.GetProperty("items").EnumerateArray().Select(e => (
                        Key: e.GetProperty("key").GetString() ?? "",
                        ValueB64: e.GetProperty("value_b64").GetString() ?? ""))];
                }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException)
                {
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                }
                // Атомарность батча: домены и строгий base64 проверяются ДО
                // любой мутации state.Settings (07-api.md §2, S3WorkerSettingsKeys).
                if (items.Count == 0 || items.Any(i => !IsDomainKey(i.Key) || !IsValidBase64(i.ValueB64)))
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                lock (state.Sync)
                {
                    if (state.RejectAllWrites
                        || (state.RejectWritePrefix is { Length: > 0 } rejectPrefix
                            && items.Any(i => i.Key.StartsWith(rejectPrefix, StringComparison.Ordinal))))
                        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                    foreach (var (key, valueB64) in items)
                    {
                        state.Settings.TryGetValue(key, out var old);
                        state.Settings[key] = (valueB64, ++state.Revision, old.Version + 1);
                        state.WriteHistory.Add((key, valueB64));
                    }
                }
                return Results.Json(new { written = items.Count });
            }
        });
        app.MapPost("/api/s3worker/settings/read", async (HttpContext context) =>
        {
            var denied = Guard(context, state);
            if (denied is not null) return denied;
            Interlocked.Increment(ref state.SettingsReads);
            using var doc = await TryReadJsonAsync(context);
            if (doc is null) return Results.StatusCode(StatusCodes.Status400BadRequest);
            {
                string[] prefixes;
                try
                {
                    prefixes = [.. doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(e => e.GetString() ?? "")];
                }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException)
                {
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                }
                if (prefixes.Length == 0 || prefixes.Any(p => !IsDomainPrefix(p)))
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                Task? pause = null;
                // Тестовый клиент с хоста помечает запросы заголовком, чтобы пауза
                // применялась только к запросам воркера из контейнера.
                if (!context.Request.Headers.ContainsKey("X-Datacluster-Test-Client"))
                {
                    lock (state.Sync)
                    {
                        if (state.PauseReadPrefix is { Length: > 0 } pausePrefix
                            && state.PauseReadGate is not null
                            && prefixes.Any(p => p.StartsWith(pausePrefix, StringComparison.Ordinal)))
                        {
                            state.PauseEngaged = true;
                            pause = state.PauseReadGate.Task;
                        }
                    }
                }
                if (pause is not null) await pause;
                lock (state.Sync)
                {
                    var items = state.Settings
                        .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                        .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                        .Select(kv => new
                        {
                            key = kv.Key,
                            value_b64 = kv.Value.ValueB64,
                            mod_revision = kv.Value.ModRevision,
                            version = kv.Value.Version,
                        })
                        .ToArray();
                    return Results.Json(new { items });
                }
            }
        });
        app.MapPost("/api/s3worker/settings/delete", async (HttpContext context) =>
        {
            var denied = Guard(context, state);
            if (denied is not null) return denied;
            Interlocked.Increment(ref state.SettingsDeletes);
            using var doc = await TryReadJsonAsync(context);
            if (doc is null) return Results.StatusCode(StatusCodes.Status400BadRequest);
            {
                string[] prefixes;
                try
                {
                    prefixes = [.. doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(e => e.GetString() ?? "")];
                }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException)
                {
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                }
                if (prefixes.Length == 0 || prefixes.Any(p => !InDomain(p, out _)))
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                lock (state.Sync)
                {
                    var keys = state.Settings.Keys
                        .Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
                        .ToArray();
                    foreach (var key in keys) state.Settings.TryRemove(key, out _);
                    return Results.Json(new { deleted = keys.Length });
                }
            }
        });
        app.MapPost("/api/s3worker/heartbeat", async (HttpContext context) =>
        {
            var denied = Guard(context, state);
            if (denied is not null) return denied;
            using var doc = await TryReadJsonAsync(context);
            if (doc is null) return Results.StatusCode(StatusCodes.Status400BadRequest);
            {
                try
                {
                    var root = doc.RootElement;
                    var heartbeat = new FakeHeartbeat(
                        root.GetProperty("instance").GetString() ?? "",
                        root.GetProperty("address").GetString() ?? "",
                        root.GetProperty("leader_claim").GetBoolean(),
                        root.GetProperty("unix").GetInt64());
                    if (heartbeat.Instance.Length == 0 || heartbeat.Unix <= 0)
                        return Results.StatusCode(StatusCodes.Status400BadRequest);
                    lock (state.Sync) state.Heartbeats.Add(heartbeat);
                    return Results.Json(new { accepted = true });
                }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException)
                {
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                }
            }
        });
    }

    private static IResult? Guard(HttpContext context, State state)
    {
        var cert = context.Connection.ClientCertificate;
        if (cert is null)
        {
            Interlocked.Increment(ref state.DeniedCalls);
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }
        if (!string.Equals(CommonName(cert), "s3worker", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref state.DeniedCalls);
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        return null;
    }

    private static string? CommonName(X509Certificate2 certificate)
    {
        foreach (var part in certificate.Subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return trimmed[3..].Trim();
        }
        return null;
    }

    private static async Task<JsonDocument?> TryReadJsonAsync(HttpContext context)
    {
        try
        {
            var body = await new StreamReader(context.Request.Body).ReadToEndAsync(context.RequestAborted);
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsDomainKey(string? key)
        => key is not null && InDomain(key, out var prefix) && key.Length > prefix.Length;

    private static bool IsDomainPrefix(string? prefix)
        => prefix is not null
           && (InDomain(prefix, out _)
               || string.Equals(prefix, "/settings/s3worker/bucket", StringComparison.Ordinal));

    // Строгий base64 без пробелов (по образцу S3WorkerSettingsKeys.IsValidBase64).
    private static bool IsValidBase64(string? value)
        => value is not null
           && value.All(c => !char.IsWhiteSpace(c))
           && Convert.TryFromBase64String(value, new byte[(value.Length * 3 + 3) / 4], out _);

    private static bool InDomain(string value, out string prefix)
    {
        if (value.StartsWith("/s3/clusters/", StringComparison.Ordinal)) { prefix = "/s3/clusters/"; return true; }
        if (value.StartsWith("/s3worker/", StringComparison.Ordinal)) { prefix = "/s3worker/"; return true; }
        prefix = string.Empty;
        return false;
    }

    public string Summary()
    {
        lock (_state.Sync)
            return string.Join('\n',
                $"port={Port} fakeUrl={FakeUrl} discoveryCalls={DiscoveryCalls}",
                $"serverCertInstances=[{string.Join(",", _state.ServerCertInstances)}]",
                $"settingsWrites={SettingsWrites} settingsReads={SettingsReads} settingsDeletes={SettingsDeletes} deniedCalls={DeniedCalls}",
                $"settings=[{string.Join(",", _state.Settings.Keys)}]",
                $"values=[{string.Join("; ", _state.Settings
                    .Where(kv => !kv.Key.Contains("secrets", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => kv.Key + "=" + DataCluster.S3Worker.Core.ClusterClaims.Redact(
                        Encoding.UTF8.GetString(Convert.FromBase64String(kv.Value.ValueB64)))))}]",
                $"heartbeats=[{string.Join("; ", _state.Heartbeats.Select(h => $"{h.Instance}:{h.Address}:{h.LeaderClaim}:{h.Unix}"))}]");
    }

    public async ValueTask DisposeAsync()
    {
        // Досрочное падение сценария с armed-паузой не должно удерживать
        // незавершённый запрос воркера на StopAsync.
        ReleasePauseRead();
        await _app.StopAsync(TimeSpan.FromSeconds(5));
        await _app.DisposeAsync();
        _state.ServerCert.Dispose();
        _state.Ca.Dispose();
    }
}
