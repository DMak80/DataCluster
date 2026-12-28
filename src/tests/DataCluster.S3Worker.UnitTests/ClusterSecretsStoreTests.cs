using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Хранилище пер-кластерных секретов канала 3
// (arch/s3worker/04-security.md §1, arch/s3-clusters/06-secrets.md §1–§2).
public sealed class ClusterSecretsStoreTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string ConfigKey = "/s3/clusters/demo/config";
    private const string SecretsKey = "/s3/clusters/demo/secrets";
    private const string Alnum32 = "^[A-Za-z0-9]{32}\\z";

    private static readonly (string AccessKey, string SecretKey) SpecialPair =
        ("EtcdBackupKey0123456789EtcdBackupKey0123", "EtcdBackupSec0123456789EtcdBackupSec0123");

    // Ин-мемориальный канал 3: три операции настроек, mod_revision/version,
    // инъекция «проигрыша гонки» на записи и готовое value_b64 для негативных кейсов.
    private sealed class InMemorySettingsHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Value, ulong ModRevision, ulong Version, bool IsEncodedB64)> _items
            = new(StringComparer.Ordinal);
        private ulong _revision;
        public int WriteCount { get; private set; }
        public List<string> Calls { get; } = [];
        public Func<string, string, string?>? OverrideValue { get; set; }

        // Обычное значение домена: ответ чтения кодирует его в value_b64.
        public void SetValue(string key, string value)
        {
            _revision++;
            _items[key] = (value, _revision, 1, false);
        }

        // Готовое (в том числе битое) value_b64: ответ чтения отдаёт его без перекодирования.
        public void SetValueB64(string key, string valueB64)
        {
            _revision++;
            _items[key] = (valueB64, _revision, 1, true);
        }

        public string? Snapshot(string key) => _items.TryGetValue(key, out var item) ? item.Value : null;

        public void Remove(string key) => _items.Remove(key);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(request.RequestUri!.AbsolutePath);
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);
            switch (request.RequestUri.AbsolutePath)
            {
                case "/api/s3worker/settings":
                {
                    var written = 0;
                    foreach (var element in doc.RootElement.GetProperty("items").EnumerateArray())
                    {
                        var key = element.GetProperty("key").GetString()!;
                        if (!SettingsClient.IsDomainKey(key))
                            return Respond("{}", HttpStatusCode.BadRequest);
                        var proposed = Encoding.UTF8.GetString(
                            Convert.FromBase64String(element.GetProperty("value_b64").GetString()!));
                        var value = OverrideValue?.Invoke(key, proposed) ?? proposed;
                        _revision++;
                        var version = _items.TryGetValue(key, out var prev) ? prev.Version + 1 : 1;
                        _items[key] = (value, _revision, version, false);
                        written++;
                        WriteCount++;
                    }
                    return Respond($"{{\"written\":{written}}}");
                }
                case "/api/s3worker/settings/read":
                {
                    var prefixes = doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(p => p.GetString()!).ToArray();
                    if (prefixes.Any(p => !SettingsClient.IsDomainPrefix(p)))
                        return Respond("{}", HttpStatusCode.BadRequest);
                    var items = _items
                        .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
                        .Select(kv => new SettingsReadItem(
                            kv.Key,
                            kv.Value.IsEncodedB64
                                ? kv.Value.Value
                                : Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value.Value)),
                            kv.Value.ModRevision, kv.Value.Version))
                        .ToArray();
                    return Respond(JsonSerializer.Serialize(
                        new { items }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                }
                case "/api/s3worker/settings/delete":
                {
                    var prefixes = doc.RootElement.GetProperty("prefixes").EnumerateArray()
                        .Select(p => p.GetString()!).ToArray();
                    if (prefixes.Any(p => !SettingsClient.IsDomainPrefix(p)))
                        return Respond("{}", HttpStatusCode.BadRequest);
                    var keys = _items.Keys
                        .Where(key => prefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)))
                        .ToArray();
                    foreach (var key in keys)
                        _items.Remove(key);
                    return Respond($"{{\"deleted\":{keys.Length}}}");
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
        public InMemorySettingsHandler Handler { get; } = new();
        private readonly HttpClient _http;
        public SettingsRepository Repository { get; }
        public ClusterSecretsStore Store { get; }

        public Fixture(
            (string AccessKey, string SecretKey)? specialPair = null,
            Func<string, string?>? getenv = null,
            bool etcdBackup = true)
        {
            _http = new HttpClient(Handler);
            Repository = new SettingsRepository(_http, BaseUrl);
            Store = new ClusterSecretsStore(
                Repository, specialPair ?? ("", ""), getenv ?? (_ => null));
            SeedConfig(backup: etcdBackup);
        }

        public void SeedConfig(bool backup = false, string cluster = "demo")
            => Handler.SetValue($"/s3/clusters/{cluster}/config",
                DomainJson.Canonical(new ClusterConfig("owns3", 1, 1760156800, EtcdBackup: backup ? true : null)));

        public void Dispose() => _http.Dispose();
    }

    private static ClusterSecrets Canonical(string rootUser, string rootPassword,
        string backupsAccess, string backupsSecret, string panelAccess, string panelSecret)
        => new(rootUser, rootPassword,
        [
            new ClusterAccessKey("backups", backupsAccess, backupsSecret, "read-write"),
            new ClusterAccessKey("panel", panelAccess, panelSecret, "read-only"),
        ]);

    private static string[] GeneratedValues(ClusterSecrets secrets)
    {
        var keys = secrets.AccessKeys!;
        return
        [
            secrets.RootPassword,
            keys[0].AccessKey, keys[0].SecretKey,
            keys[1].AccessKey, keys[1].SecretKey,
        ];
    }

    [Fact]
    public async Task Ensure_GeneratesCanonicalRootUserAndAccessKeys()
    {
        using var fixture = new Fixture(etcdBackup: false);
        var secrets = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value;
        secrets.Should().NotBeNull();
        DomainValidation.IsCanonicalSecrets(secrets).Should().BeTrue();
        secrets!.RootUser.Should().Be("s3w-demo-root");
        secrets.AccessKeys.Should().HaveCount(2);
        secrets.AccessKeys![0].Name.Should().Be("backups");
        secrets.AccessKeys[0].Policy.Should().Be("read-write");
        secrets.AccessKeys[1].Name.Should().Be("panel");
        secrets.AccessKeys[1].Policy.Should().Be("read-only");

        var raw = fixture.Handler.Snapshot(SecretsKey)!;
        using var doc = JsonDocument.Parse(raw);
        doc.RootElement.EnumerateObject().Select(p => p.Name).Should()
            .Equal("root_user", "root_password", "access_keys");
        foreach (var keyElement in doc.RootElement.GetProperty("access_keys").EnumerateArray())
            keyElement.EnumerateObject().Select(p => p.Name).Should()
                .Equal("name", "access_key", "secret_key", "policy");
        DomainValidation.IsCanonicalSecrets(
            DomainValidation.TryParseSecrets(raw).Throw().Value).Should().BeTrue();
    }

    [Fact]
    public async Task Ensure_ValuesAre32CharAlnum()
    {
        using var fixture = new Fixture(etcdBackup: false);
        var first = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value!;
        var values = GeneratedValues(first);
        values.Should().OnlyContain(v => Regex.IsMatch(v, Alnum32));

        fixture.SeedConfig(cluster: "demo2");
        var second = (await fixture.Store.EnsureAsync("demo2", CancellationToken.None)).Throw().Value!;
        var all = values.Concat(GeneratedValues(second)).ToArray();
        all.Should().OnlyHaveUniqueItems();
        second.RootUser.Should().Be("s3w-demo2-root");
    }

    [Fact]
    public async Task Ensure_ExistingKeyIsIdempotent()
    {
        using var fixture = new Fixture(etcdBackup: false);
        var existing = Canonical("s3w-demo-root", "ExistingRootPassword00000000000000",
            "ExistingBackupAccess0000000000000000", "ExistingBackupSecret0000000000000000",
            "ExistingPanelAccess00000000000000000", "ExistingPanelSecret00000000000000000");
        var raw = DomainJson.Canonical(existing);
        fixture.Handler.SetValue(SecretsKey, raw);

        var first = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value;
        var second = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value;
        DomainJson.Canonical(first).Should().Be(raw);
        DomainJson.Canonical(second).Should().Be(raw);
        fixture.Handler.Snapshot(SecretsKey).Should().Be(raw);
        fixture.Handler.WriteCount.Should().Be(0);
    }

    [Fact]
    public async Task Ensure_EtcdBackupUsesSpecialPairForBackups()
    {
        using var fixture = new Fixture(specialPair: SpecialPair, etcdBackup: false);
        fixture.SeedConfig(backup: true);
        var secrets = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value!;
        var backups = secrets.AccessKeys![0];
        backups.Name.Should().Be("backups");
        backups.Policy.Should().Be("read-write");
        backups.AccessKey.Should().Be(SpecialPair.AccessKey);
        backups.SecretKey.Should().Be(SpecialPair.SecretKey);
        DomainValidation.IsCanonicalSecrets(secrets).Should().BeTrue();
    }

    [Fact]
    public async Task Ensure_GeneratesRootAndPanelForEtcdBackup()
    {
        using var fixture = new Fixture(specialPair: SpecialPair, etcdBackup: false);
        fixture.SeedConfig(backup: true);
        var secrets = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value!;
        secrets.RootUser.Should().Be("s3w-demo-root");
        secrets.RootPassword.Should().MatchRegex(Alnum32);
        var panel = secrets.AccessKeys![1];
        panel.Name.Should().Be("panel");
        panel.Policy.Should().Be("read-only");
        panel.AccessKey.Should().MatchRegex(Alnum32);
        panel.SecretKey.Should().MatchRegex(Alnum32);
        new[] { secrets.RootPassword, panel.AccessKey, panel.SecretKey }
            .Should().NotContain(SpecialPair.AccessKey)
            .And.NotContain(SpecialPair.SecretKey);
        DomainValidation.IsCanonicalSecrets(secrets).Should().BeTrue();
    }

    [Fact]
    public async Task Ensure_HalfSpecialPairFailsWithoutValues()
    {
        const string sentinelAccess = "SENTINEL_ACCESS_HALF_0123456789012345";
        const string sentinelSecret = "SENTINEL_SECRET_HALF_0123456789012345";
        Func<string, string?> bothEnv = name =>
            name == S3WorkerEnv.EtcdBackupAccessKeyEnv ? sentinelAccess
            : name == S3WorkerEnv.EtcdBackupSecretKeyEnv ? sentinelSecret : null;
        ((string, string) Pair, Func<string, string?> Getenv)[] cases =
        [
            // Явная полупара не смешивается с env, даже если env содержит полную пару.
            ((sentinelAccess, ""), bothEnv),
            (("", sentinelSecret), bothEnv),
            // Полупара в env при пустой явной паре.
            (("", ""), name => name == S3WorkerEnv.EtcdBackupAccessKeyEnv ? sentinelAccess : null),
            (("", ""), _ => null),
        ];
        foreach (var (pair, getenv) in cases)
        {
            using var fixture = new Fixture(specialPair: pair, getenv: getenv);
            var result = await fixture.Store.EnsureAsync("demo", CancellationToken.None);
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain(S3WorkerEnv.EtcdBackupAccessKeyEnv)
                .And.Contain(S3WorkerEnv.EtcdBackupSecretKeyEnv)
                .And.NotContain(sentinelAccess).And.NotContain(sentinelSecret);
            fixture.Handler.Snapshot(SecretsKey).Should().BeNull();
            fixture.Handler.WriteCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task TryRead_CorruptOrIncompleteFailsNoRegeneration()
    {
        var incomplete = DomainJson.Canonical(new ClusterSecrets("s3w-demo-root", "WEAK_ROOT_PW",
            [new ClusterAccessKey("panel", "ak", "sk", "read-only")]));
        (string Key, string Raw, bool RawB64)[] broken =
        [
            (SecretsKey, "not-base64!!!", true),
            (SecretsKey, """{"root_password":"SUPER_SECRET_CORRUPT_SENTINEL","access_keys":[}""", false),
            (SecretsKey, incomplete, false),
        ];
        foreach (var (key, raw, isRawB64) in broken)
        {
            using var fixture = new Fixture();
            if (isRawB64)
                fixture.Handler.SetValueB64(key, raw);
            else
                fixture.Handler.SetValue(key, raw);

            var read = await fixture.Store.TryReadAsync("demo", CancellationToken.None);
            read.IsSuccess.Should().BeFalse();
            read.Error!.Message.Should().NotContain("SUPER_SECRET_CORRUPT_SENTINEL")
                .And.NotContain("WEAK_ROOT_PW")
                .And.Contain(SecretsKey);
            if (isRawB64)
                read.Error!.Message.Should().Contain("value_b64 is invalid");

            var ensured = await fixture.Store.EnsureAsync("demo", CancellationToken.None);
            ensured.IsSuccess.Should().BeFalse();
            ensured.Error!.Message.Should().NotContain("SUPER_SECRET_CORRUPT_SENTINEL")
                .And.NotContain("WEAK_ROOT_PW")
                .And.Contain(SecretsKey);
            if (isRawB64)
                ensured.Error!.Message.Should().Contain("value_b64 is invalid");
            fixture.Handler.Snapshot(SecretsKey).Should().Be(raw);
            fixture.Handler.WriteCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task TryRead_AbsentReturnsNull()
    {
        using var fixture = new Fixture();
        var read = await fixture.Store.TryReadAsync("demo", CancellationToken.None);
        read.Throw().Value.Should().BeNull();
        fixture.Handler.WriteCount.Should().Be(0);

        fixture.Handler.SetValue(ConfigKey, "{}");
        var incompleteConfig = await fixture.Store.EnsureAsync("demo", CancellationToken.None);
        incompleteConfig.IsSuccess.Should().BeFalse();
        fixture.Handler.SetValue(ConfigKey, "{not-json");
        var brokenConfig = await fixture.Store.EnsureAsync("demo", CancellationToken.None);
        brokenConfig.IsSuccess.Should().BeFalse();
        fixture.Handler.Snapshot(SecretsKey).Should().BeNull();
        fixture.Handler.WriteCount.Should().Be(0);

        // Кластер без config: генерация секретов не выполняется.
        var noConfig = await fixture.Store.EnsureAsync("noconfig", CancellationToken.None);
        noConfig.IsSuccess.Should().BeFalse();
        fixture.Handler.Snapshot("/s3/clusters/noconfig/secrets").Should().BeNull();
        fixture.Handler.WriteCount.Should().Be(0);
    }

    [Fact]
    public async Task Ensure_LostRaceReturnsFirstWriter()
    {
        using var fixture = new Fixture(etcdBackup: false);
        var firstWriter = Canonical("s3w-demo-root", "FirstWriterRootPassword0000000000",
            "FirstWriterBackupAccess000000000000000", "FirstWriterBackupSecret000000000000000",
            "FirstWriterPanelAccess0000000000000000", "FirstWriterPanelSecret0000000000000000");
        var firstWriterRaw = DomainJson.Canonical(firstWriter);
        fixture.Handler.OverrideValue = (key, _) =>
            string.Equals(key, SecretsKey, StringComparison.Ordinal) ? firstWriterRaw : null;

        var result = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value;
        DomainJson.Canonical(result).Should().Be(firstWriterRaw);
        fixture.Handler.Snapshot(SecretsKey).Should().Be(firstWriterRaw);
        fixture.Handler.WriteCount.Should().Be(1);
    }

    [Fact]
    public async Task Diagnostic_NoSecretValuesInError()
    {
        const string specialAccessSentinel = "SPECIAL_PAIR_ACCESS_SENTINEL_0123456789012";
        const string specialSecretSentinel = "SPECIAL_PAIR_SECRET_SENTINEL_0123456789012";
        const string brokenJsonSentinel = "BROKEN_JSON_SECRET_SENTINEL";
        const string base64Sentinel = "INVALID_B64_SECRET_SENTINEL";

        // Полный config с etcd_backup=true и полупара спец-пары: отказ на ветке
        // проверки спец-пары работает с реальными маркерными значениями (явным
        // access_key и env secret_key), которые не должны попасть в диагностику.
        using var fixture = new Fixture(
            specialPair: (specialAccessSentinel, ""),
            getenv: name => name == S3WorkerEnv.EtcdBackupSecretKeyEnv ? specialSecretSentinel : null,
            etcdBackup: true);
        var errors = new List<string>();

        var halfPair = await fixture.Store.EnsureAsync("demo", CancellationToken.None);
        halfPair.IsSuccess.Should().BeFalse();
        errors.Add(halfPair.Error!.Message);

        fixture.Handler.SetValue(SecretsKey,
            $$"""{"root_password":"{{brokenJsonSentinel}}","access_keys":[}""");
        var brokenJson = await fixture.Store.TryReadAsync("demo", CancellationToken.None);
        brokenJson.IsSuccess.Should().BeFalse();
        errors.Add(brokenJson.Error!.Message);

        fixture.Handler.SetValueB64(SecretsKey, base64Sentinel);
        var brokenB64 = await fixture.Store.EnsureAsync("demo", CancellationToken.None);
        brokenB64.IsSuccess.Should().BeFalse();
        errors.Add(brokenB64.Error!.Message);

        var errorMessage = string.Join("\n", errors);
        errorMessage.Should().NotContain(specialAccessSentinel)
            .And.NotContain(specialSecretSentinel)
            .And.NotContain(brokenJsonSentinel)
            .And.NotContain(base64Sentinel)
            .And.NotContain("BEGIN PRIVATE KEY")
            .And.Contain(S3WorkerEnv.EtcdBackupAccessKeyEnv)
            .And.Contain(S3WorkerEnv.EtcdBackupSecretKeyEnv)
            .And.Contain(SecretsKey)
            .And.Contain("value_b64 is invalid");
    }

    [Fact]
    public async Task Rotate_ReissuesRootPasswordAndAccessKeysKeepingRootUser()
    {
        using var fixture = new Fixture(etcdBackup: false);
        var before = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value!;
        var beforeValues = GeneratedValues(before);
        var rawBefore = fixture.Handler.Snapshot(SecretsKey);
        var writesBefore = fixture.Handler.WriteCount;

        var rotated = (await fixture.Store.RotateAsync("demo", CancellationToken.None)).Throw().Value;

        rotated.Should().NotBeNull();
        DomainValidation.IsCanonicalSecrets(rotated).Should().BeTrue();
        rotated!.RootUser.Should().Be("s3w-demo-root");
        rotated.AccessKeys.Should().HaveCount(2);
        rotated.AccessKeys![0].Name.Should().Be("backups");
        rotated.AccessKeys[0].Policy.Should().Be("read-write");
        rotated.AccessKeys[1].Name.Should().Be("panel");
        rotated.AccessKeys[1].Policy.Should().Be("read-only");
        var afterValues = GeneratedValues(rotated);
        afterValues.Should().OnlyContain(v => Regex.IsMatch(v, Alnum32));
        afterValues.Should().NotIntersectWith(beforeValues);
        fixture.Handler.Snapshot(SecretsKey).Should().Be(DomainJson.Canonical(rotated));
        fixture.Handler.Snapshot(SecretsKey).Should().NotBe(rawBefore);
        (fixture.Handler.WriteCount - writesBefore).Should().Be(1);

        // Отсутствие/битость/неканоничность ключа — отказ без тихой перегенерации.
        using var absent = new Fixture(etcdBackup: false);
        var absentResult = await absent.Store.RotateAsync("demo", CancellationToken.None);
        absentResult.IsSuccess.Should().BeFalse();
        absentResult.Error!.Message.Should().Contain(SecretsKey);
        absent.Handler.Snapshot(SecretsKey).Should().BeNull();
        absent.Handler.WriteCount.Should().Be(0);

        using var broken = new Fixture(etcdBackup: false);
        broken.Handler.SetValue(SecretsKey,
            """{"root_user":"s3w-demo-root","root_password":"ROTATE_BROKEN_SECRET_SENTINEL"}""");
        var brokenResult = await broken.Store.RotateAsync("demo", CancellationToken.None);
        brokenResult.IsSuccess.Should().BeFalse();
        brokenResult.Error!.Message.Should().Contain(SecretsKey)
            .And.NotContain("ROTATE_BROKEN_SECRET_SENTINEL");
        broken.Handler.Snapshot(SecretsKey).Should().Contain("ROTATE_BROKEN_SECRET_SENTINEL");
        broken.Handler.WriteCount.Should().Be(0);

        // Без config нельзя определить etcd_backup: отказ вместо генерации backups.
        using var noConfig = new Fixture(etcdBackup: false);
        noConfig.Handler.SetValue(SecretsKey, DomainJson.Canonical(before));
        noConfig.Handler.Remove(ConfigKey);
        var noConfigResult = await noConfig.Store.RotateAsync("demo", CancellationToken.None);
        noConfigResult.IsSuccess.Should().BeFalse();
        noConfigResult.Error!.Message.Should().Contain(ConfigKey);
        noConfig.Handler.Snapshot(SecretsKey).Should().Be(DomainJson.Canonical(before));
        noConfig.Handler.WriteCount.Should().Be(0);

        // Чужой writer перекрыл нашу запись: послезаписная сверка отдаёт waiting-secrets.
        const string foreignSentinel = "FOREIGN_WRITER_ROOT_SENTINEL_012345678";
        using var raced = new Fixture(etcdBackup: false);
        raced.Handler.SetValue(SecretsKey, DomainJson.Canonical(before));
        var foreign = Canonical("s3w-demo-root", foreignSentinel,
            "ForeignBackupAccess0000000000000000", "ForeignBackupSecret0000000000000000",
            "ForeignPanelAccess00000000000000000", "ForeignPanelSecret00000000000000000");
        raced.Handler.OverrideValue = (key, _) =>
            string.Equals(key, SecretsKey, StringComparison.Ordinal) ? DomainJson.Canonical(foreign) : null;
        var foreignResult = await raced.Store.RotateAsync("demo", CancellationToken.None);
        foreignResult.IsSuccess.Should().BeFalse();
        foreignResult.Error!.Message.Should().Contain("waiting-secrets")
            .And.NotContain(foreignSentinel);
        raced.Handler.Snapshot(SecretsKey).Should().Be(DomainJson.Canonical(foreign));
        raced.Handler.WriteCount.Should().Be(1);
    }

    [Fact]
    public async Task Rotate_EtcdBackupReusesSpecialPairAndRejectsHalfPair()
    {
        using var fixture = new Fixture(specialPair: SpecialPair, etcdBackup: true);
        var before = (await fixture.Store.EnsureAsync("demo", CancellationToken.None)).Throw().Value!;
        var writesBefore = fixture.Handler.WriteCount;

        var rotated = (await fixture.Store.RotateAsync("demo", CancellationToken.None)).Throw().Value!;

        DomainValidation.IsCanonicalSecrets(rotated).Should().BeTrue();
        rotated.RootUser.Should().Be("s3w-demo-root");
        rotated.RootPassword.Should().MatchRegex(Alnum32)
            .And.NotBe(before.RootPassword);
        rotated.AccessKeys![0].Name.Should().Be("backups");
        rotated.AccessKeys[0].Policy.Should().Be("read-write");
        rotated.AccessKeys[0].AccessKey.Should().Be(SpecialPair.AccessKey);
        rotated.AccessKeys[0].SecretKey.Should().Be(SpecialPair.SecretKey);
        rotated.AccessKeys[1].Name.Should().Be("panel");
        rotated.AccessKeys[1].Policy.Should().Be("read-only");
        rotated.AccessKeys[1].AccessKey.Should().MatchRegex(Alnum32);
        rotated.AccessKeys[1].SecretKey.Should().MatchRegex(Alnum32);
        new[] { rotated.RootPassword, rotated.AccessKeys[1].AccessKey, rotated.AccessKeys[1].SecretKey }
            .Should().OnlyContain(v => Regex.IsMatch(v, Alnum32))
            .And.NotContain(SpecialPair.AccessKey).And.NotContain(SpecialPair.SecretKey);
        (fixture.Handler.WriteCount - writesBefore).Should().Be(1);

        const string sentinelAccess = "ROTATE_HALF_ACCESS_SENTINEL_01234567890";
        const string sentinelSecret = "ROTATE_HALF_SECRET_SENTINEL_01234567890";
        using var half = new Fixture(specialPair: (sentinelAccess, ""), etcdBackup: true);
        half.Handler.SetValue(SecretsKey, DomainJson.Canonical(Canonical(
            "s3w-demo-root", "ExistingRootPassword0000000000000000",
            "ExistingBackupAccess0000000000000000", "ExistingBackupSecret0000000000000000",
            "ExistingPanelAccess00000000000000000", "ExistingPanelSecret00000000000000000")));
        var halfResult = await half.Store.RotateAsync("demo", CancellationToken.None);
        halfResult.IsSuccess.Should().BeFalse();
        halfResult.Error!.Message.Should().Contain(S3WorkerEnv.EtcdBackupAccessKeyEnv)
            .And.Contain(S3WorkerEnv.EtcdBackupSecretKeyEnv)
            .And.NotContain(sentinelAccess).And.NotContain(sentinelSecret);
        half.Handler.Snapshot(SecretsKey).Should().NotBeNull();
        half.Handler.WriteCount.Should().Be(0);

        // Полупара в env при пустой явной паре также отвергается.
        using var envHalf = new Fixture(
            specialPair: ("", ""),
            getenv: name => name == S3WorkerEnv.EtcdBackupAccessKeyEnv ? sentinelAccess : null,
            etcdBackup: true);
        envHalf.Handler.SetValue(SecretsKey, half.Handler.Snapshot(SecretsKey)!);
        var envHalfResult = await envHalf.Store.RotateAsync("demo", CancellationToken.None);
        envHalfResult.IsSuccess.Should().BeFalse();
        envHalfResult.Error!.Message.Should().Contain(S3WorkerEnv.EtcdBackupAccessKeyEnv)
            .And.Contain(S3WorkerEnv.EtcdBackupSecretKeyEnv)
            .And.NotContain(sentinelAccess);
        envHalf.Handler.WriteCount.Should().Be(0);
    }
}
