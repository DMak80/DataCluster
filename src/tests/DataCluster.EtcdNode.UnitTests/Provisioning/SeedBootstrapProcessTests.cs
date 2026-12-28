using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Bootstrap seed'а (arch/etcdnode/processes/d-seed-lifecycle.md §0):
// member check ДО записей; запись ТОЛЬКО отсутствующих ключей /settings/**,
// /workers/api_tls/etcdnode, /workers/api_tls/clients/etcdnode (внутренний
// клиентский серт — 00-etcd-contract.md §1/§5) и /etcd/config (гард version==0).
public class SeedBootstrapProcessTests
{
    private const string Endpoint = "http://localhost:2379";

    private static IReadOnlyDictionary<string, string> Settings() => new Dictionary<string, string>
    {
        [SettingsKeys.ThresholdsNodeBootSec] = "100",
        [SettingsKeys.DockerNetwork] = "contour",
        [SettingsKeys.S3CaPem] = "S3-CA", // вызывающий включает только при заданном env
    };

    private static SeedBootstrapProcess NewProcess(
        IEtcdGateway gateway, IReadOnlyDictionary<string, string>? settings = null,
        string? certJson = null, int? nodes = 3)
        => new(gateway, Endpoint, settings ?? Settings(), certJson, nodes, 1756500000);

    [Fact]
    public async Task SingleMember_WritesSettingsAndCertAndConfig()
    {
        var gateway = new FakeSeedGateway
        {
            Members = [Seed()],
        };

        var process = NewProcess(
            gateway,
            certJson: """{"cert_pem":"C","key_pem":"K","client_ca_pem":"CA","updated_unix":1,"updated_by":"etcdnode-seed"}""");

        // Фазовый подход (задача 6): member check → запись отсутствующих ключей
        // (wrapper ExecuteAsync удалён; бутстрап ведёт EtcdAuthProcess).
        var check = await process.CheckMembersAsync(TestContext.Current.CancellationToken);
        check.IsSuccess.Should().BeTrue(check.Error?.Message);
        check.Value.OthersPresent.Should().BeFalse("seed один — бутстрап-запись разрешена");

        var written = await process.WriteMissingAsync(TestContext.Current.CancellationToken);
        written.IsSuccess.Should().BeTrue(written.Error?.Message);
        written.Value.Should().Be(3, "all absent /settings/** keys are written");
        gateway.Store[SettingsKeys.ThresholdsNodeBootSec].Should().Be("100");
        gateway.Store[SettingsKeys.DockerNetwork].Should().Be("contour");
        gateway.Store[SettingsKeys.S3CaPem].Should().Be("S3-CA");
        var cert = gateway.Store[EtcdDomainKeys.CertKey];
        cert.Should().Contain("client_ca_pem");
        gateway.Store[EtcdDomainKeys.ConfigKey].Should().Be("""{"nodes":3,"created_unix":1756500000}""");
    }

    [Fact]
    public async Task ExistingKeys_NeverOverwritten()
    {
        var gateway = new FakeSeedGateway
        {
            Members = [Seed()],
        };
        gateway.Store[SettingsKeys.ThresholdsNodeBootSec] = "manual";
        gateway.Store[EtcdDomainKeys.CertKey] = "panel-cert";
        gateway.Store[EtcdDomainKeys.ConfigKey] = """{"nodes":5,"created_unix":100}""";

        var process = NewProcess(
            gateway, certJson: """{"cert_pem":"C","key_pem":"K"}""", nodes: 3);
        var check = await process.CheckMembersAsync(TestContext.Current.CancellationToken);
        check.Value.OthersPresent.Should().BeFalse();
        var written = await process.WriteMissingAsync(TestContext.Current.CancellationToken);

        written.IsSuccess.Should().BeTrue();
        gateway.Store[SettingsKeys.ThresholdsNodeBootSec].Should().Be("manual");
        gateway.Store[EtcdDomainKeys.CertKey].Should().Be("panel-cert");
        gateway.Store[EtcdDomainKeys.ConfigKey].Should().Be("""{"nodes":5,"created_unix":100}""");
        gateway.Store[SettingsKeys.S3CaPem].Should().Be("S3-CA", "absent keys are still written");
    }

    [Fact]
    public async Task ExistingAdminPanelServiceAndApiCertKeys_NeverOverwritten()
    {
        var gateway = new FakeSeedGateway
        {
            Members = [Seed()],
        };

        const string PanelPasswordHash = "panel-password-hash";
        const string PanelTlsCert = "panel-tls-cert";
        const string PanelTlsKey = "panel-tls-key";
        const string PanelImage = "manual/adminpanel:prod";
        const string PanelServerJson =
            """{"cert_pem":"PANEL-CERT","key_pem":"PANEL-KEY","client_ca_key_pem":"PANEL-CA-KEY","updated_unix":10,"updated_by":"operator"}""";
        gateway.Store[SettingsKeys.AdminPanelPasswordHash] = PanelPasswordHash;
        gateway.Store[SettingsKeys.AdminPanelTlsCert] = PanelTlsCert;
        gateway.Store[SettingsKeys.AdminPanelTlsKey] = PanelTlsKey;
        gateway.Store[SettingsKeys.ServiceImage("adminpanel")] = PanelImage;
        gateway.Store[EtcdDomainKeys.CertKey] = PanelServerJson;

        var seedSettings = new Dictionary<string, string>
        {
            [SettingsKeys.AdminPanelPasswordHash] = "seed-password-hash",
            [SettingsKeys.AdminPanelTlsCert] = "seed-panel-tls-cert",
            [SettingsKeys.AdminPanelTlsKey] = "seed-panel-tls-key",
            [SettingsKeys.ServiceImage("adminpanel")] = "datacluster/adminpanel:dev",
            [SettingsKeys.DockerNetwork] = "seed-network",
        };

        var process = NewProcess(
            gateway,
            settings: seedSettings,
            certJson:
            """{"cert_pem":"SEED-CERT","key_pem":"SEED-KEY","client_ca_pem":"SEED-CA","client_ca_key_pem":"SEED-CA-KEY","updated_unix":20,"updated_by":"etcdnode-seed"}""",
            nodes: 3);
        var check = await process.CheckMembersAsync(TestContext.Current.CancellationToken);
        check.Value.OthersPresent.Should().BeFalse();
        var written = await process.WriteMissingAsync(TestContext.Current.CancellationToken);

        written.IsSuccess.Should().BeTrue(written.Error?.Message);
        written.Value.Should().Be(1, "only the absent /settings key is written");
        gateway.Store[SettingsKeys.AdminPanelPasswordHash].Should().Be(PanelPasswordHash);
        gateway.Store[SettingsKeys.AdminPanelTlsCert].Should().Be(PanelTlsCert);
        gateway.Store[SettingsKeys.AdminPanelTlsKey].Should().Be(PanelTlsKey);
        gateway.Store[SettingsKeys.ServiceImage("adminpanel")].Should().Be(PanelImage);
        gateway.Store[EtcdDomainKeys.CertKey].Should().Be(PanelServerJson,
            "the existing server key with client_ca_key_pem is never overwritten");
        gateway.Store[SettingsKeys.DockerNetwork].Should().Be("seed-network",
            "absent keys are still written");
    }

    [Fact]
    public async Task OtherMembersPresent_NothingWritten_GracefulStopRequested()
    {
        var gateway = new FakeSeedGateway
        {
            Members = [Seed(), Managed(1)],
        };

        // Фазовый подход (задача 6): member check обнаруживает другой член →
        // НИЧЕГО не пишется. GRACEFUL_STOP self-stop исполняет EtcdAuthProcess
        // (покрыт его тестами); SeedBootstrapProcess фазы только читает/пишет.
        var process = NewProcess(gateway);
        var check = await process.CheckMembersAsync(TestContext.Current.CancellationToken);
        check.IsSuccess.Should().BeTrue();
        check.Value.OthersPresent.Should().BeTrue("в списке есть другой член");
        gateway.Store.Should().BeEmpty("member check strictly precedes any write (d-seed-lifecycle §0)");
    }

    [Fact]
    public async Task EtcdUnreachable_Failed()
    {
        var gateway = new FailingMemberListGateway();

        var process = NewProcess(gateway);
        var check = await process.CheckMembersAsync(TestContext.Current.CancellationToken);
        check.IsSuccess.Should().BeFalse("member check precedes any write; unreachable etcd fails the bootstrap");
    }

    // --- Задача 5: внутренний клиентский серт /workers/api_tls/clients/etcdnode ---

    // Выпуск при наличии CA-материала (env): ключ пишется, CN etcdnode,
    // updated_by=etcdnode (00 §1).
    [Fact]
    public async Task WriteMissing_ClientCert_Issued_WhenCaMaterialPresent()
    {
        var (caPem, caKeyPem) = GenerateCa("seed-api-ca");
        var createdUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var gateway = new FakeSeedGateway();
        var process = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), apiCertJson: null, declaredNodes: null, createdUnix,
            caMaterial: new ApiTlsCaMaterial(caPem, caKeyPem));

        var result = await process.WriteMissingAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store.ContainsKey(EtcdDomainKeys.ClientCertKey).Should().BeTrue();
        using var doc = JsonDocument.Parse(gateway.Store[EtcdDomainKeys.ClientCertKey]);
        doc.RootElement.GetProperty("updated_by").GetString().Should().Be("etcdnode");
        doc.RootElement.GetProperty("updated_unix").GetInt64().Should().Be(createdUnix);
        var certPem = doc.RootElement.GetProperty("cert_pem").GetString()!;
        using var cert = X509Certificate2.CreateFromPem(certPem);
        cert.Subject.Should().Contain("CN=etcdnode");
    }

    // Без CA-материала (env нет, JSON-ключ без CA-полей) — ключ ПРОПУСКАЕТСЯ,
    // работа продолжается, лог (g §5).
    [Fact]
    public async Task WriteMissing_ClientCert_Skipped_WhenNoCaMaterial_LogsAndContinues()
    {
        var gateway = new FakeSeedGateway();
        var logger = new CapturingLogger<SeedBootstrapProcess>();
        var process = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), apiCertJson: null, declaredNodes: null, 1756500000,
            logger: logger);

        var result = await process.WriteMissingAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        gateway.Store.ContainsKey(EtcdDomainKeys.ClientCertKey).Should().BeFalse(
            "нет CA-ключа — ключ пропущен (g §5)");
        gateway.Store.ContainsKey(SettingsKeys.ThresholdsNodeBootSec).Should().BeTrue(
            "работа продолжается: остальные ключи записаны");
        logger.Messages.Should().Contain(m => m.Contains("clients/etcdnode"));
    }

    // Ключ уже есть — НЕ перезаписывается (идемпотентность, 00 §5).
    [Fact]
    public async Task WriteMissing_ClientCert_NotOverwritten_WhenKeyExists()
    {
        var (caPem, caKeyPem) = GenerateCa("seed-api-ca");
        var gateway = new FakeSeedGateway();
        gateway.Store[EtcdDomainKeys.ClientCertKey] = "existing-client-cert";
        var process = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), apiCertJson: null, declaredNodes: null, 1756500000,
            caMaterial: new ApiTlsCaMaterial(caPem, caKeyPem));

        var result = await process.WriteMissingAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        gateway.Store[EtcdDomainKeys.ClientCertKey].Should().Be("existing-client-cert");
    }

    // CA-материал из уже записанного JSON-ключа /workers/api_tls/etcdnode
    // (client_ca_pem + client_ca_key_pem), когда env-материала нет.
    [Fact]
    public async Task WriteMissing_ClientCert_FromWrittenJsonKey_WhenEnvMaterialAbsent()
    {
        var (caPem, caKeyPem) = GenerateCa("written-ca");
        var createdUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var gateway = new FakeSeedGateway();
        gateway.Store[EtcdDomainKeys.CertKey] =
            "{\"cert_pem\":\"C\",\"key_pem\":\"K\",\"client_ca_pem\":" + JsonSerializer.Serialize(caPem)
            + ",\"client_ca_key_pem\":" + JsonSerializer.Serialize(caKeyPem)
            + ",\"updated_unix\":1,\"updated_by\":\"etcdnode-seed\"}";
        var process = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), apiCertJson: null, declaredNodes: null, createdUnix);

        var result = await process.WriteMissingAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store.ContainsKey(EtcdDomainKeys.ClientCertKey).Should().BeTrue(
            "CA-материал взят из уже записанного JSON-ключа");
    }

    // Тестовый CA (порт TestPki): self-signed с KeyCertSign — материал для
    // реального выпуска клиентского серта ApiTlsCertificateFactory.
    private static (string CaPem, string CaKeyPem) GenerateCa(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        return (ca.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    private static EtcdMember Seed() => new(1, "etcd-seed", ["http://etcd-seed:2380"], [], false);
    private static EtcdMember Managed(int k)
    {
        var name = DataCluster.EtcdNode.Core.Membership.EtcdNodeName.Format(0x00a3, (ulong)k);
        return new((ulong)(k + 1), name, [$"http://{name}:2380"], [], false);
    }

    [Fact]
    public async Task WriteMissingAsync_WritesInstallationIdOnce()
    {
        const string installationId = "00a3";
        var settings = new Dictionary<string, string>(Settings())
        {
            [SettingsKeys.InstallationId] = installationId,
        };
        var gateway = new FakeSeedGateway { Members = [Seed()] };
        var process = NewProcess(gateway, settings);

        var first = await process.WriteMissingAsync(TestContext.Current.CancellationToken);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        first.Value.Should().Be(4, "installationId + три ключа Settings()");
        gateway.Store[SettingsKeys.InstallationId].Should().Be(installationId);
        process.InstallationId.Should().Be(0x00a3);

        // Повторный bootstrap НЕ перезаписывает существующий installation ID;
        // seed перенимает фактическое значение из etcd.
        gateway.Store[SettingsKeys.InstallationId] = "beef";
        var second = await process.WriteMissingAsync(TestContext.Current.CancellationToken);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        second.Value.Should().Be(0, "все ключи уже есть");
        gateway.Store[SettingsKeys.InstallationId].Should().Be("beef");
        process.InstallationId.Should().Be(0xbeef);
    }

    // Обёртка интерфейса: member list недоступен, остальные методы не нужны.
    private sealed class FailingMemberListGateway : IEtcdGateway
    {
        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Failed(new ApplicationException("etcd unavailable")));

        private static NotSupportedException Ns() => new("not used by this test");
        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct) => throw Ns();
        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct) => throw Ns();
        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct) => throw Ns();
        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct) => throw Ns();
        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct) => throw Ns();
        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct) => throw Ns();
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct) => throw Ns();
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct) => throw Ns();
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct) => throw Ns();
        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct) => throw Ns();
        public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct) => throw Ns();
        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct) => throw Ns();
        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct) => throw Ns();
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct) => throw Ns();
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct) => throw Ns();
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct) => throw Ns();
    }

    // d-seed-lifecycle.md §0 / g-etcd-auth.md §2/§4: seed генерирует и пишет
    // спец-пару /settings/s3worker/etcd-backup/{accesskey,secretkey} txn NotExists
    // (2 × 16 байт CSPRNG = 32 строчных hex, независимые значения, без логов).
    [Fact]
    public async Task WriteMissing_GeneratesEtcdBackupPair_32LowerHex_NoOverwriteAndNoLogs()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeSeedGateway { Members = [Seed()] };
        var logger = new CapturingLogger<SeedBootstrapProcess>();
        var process = new SeedBootstrapProcess(
            gateway, Endpoint, Settings(), apiCertJson: null, declaredNodes: null, 1756500000,
            logger: logger);

        var first = await process.WriteMissingAsync(ct);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        var access = gateway.Store[SettingsKeys.S3WorkerEtcdBackupAccessKey];
        var secret = gateway.Store[SettingsKeys.S3WorkerEtcdBackupSecretKey];
        access.Should().MatchRegex("^[0-9a-f]{32}$");
        secret.Should().MatchRegex("^[0-9a-f]{32}$");
        access.Should().NotBe(secret, "два независимых CSPRNG-секрета");
        foreach (var key in new[]
                 {
                     SettingsKeys.S3WorkerEtcdBackupAccessKey,
                     SettingsKeys.S3WorkerEtcdBackupSecretKey,
                 })
            gateway.TxnRequests.Should().Contain(r =>
                r.Compare.Count == 1
                && r.Compare[0].Target == TxnTarget.Version
                && r.Compare[0].Pred == TxnPredicate.Equal
                && r.Compare[0].Num == 0
                && r.Compare[0].Key == key
                && r.Success.OfType<TxnOp.Put>().Any(p => p.Key == key));
        logger.Messages.Should().NotContain(m =>
            m.Contains(access, StringComparison.Ordinal)
            || m.Contains(secret, StringComparison.Ordinal));

        var second = await process.WriteMissingAsync(ct);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupAccessKey].Should().Be(access);
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupSecretKey].Should().Be(secret);
    }

    [Fact]
    public async Task WriteMissing_ExistingEtcdBackupPair_NeverOverwritten()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeSeedGateway { Members = [Seed()] };
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupAccessKey] = "operator-access";
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupSecretKey] = "operator-secret";
        var process = NewProcess(gateway);

        var result = await process.WriteMissingAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupAccessKey].Should().Be("operator-access");
        gateway.Store[SettingsKeys.S3WorkerEtcdBackupSecretKey].Should().Be("operator-secret");
    }
}
