using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Docker;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Tls;

// Ядро процесса K (arch/etcdnode/processes/k-worker-server-cert.md §2–§3):
// по-контейнерный выпуск, валидация на конкретное DNS-имя, идемпотентность,
// выдача по instance через txn на лидере etcd без утечки главного CA.
public class WorkerServerCertIssuerTests
{
    private const string Type = "s3worker";
    private const string InstanceA = "inst-a";
    private const string InstanceB = "inst-b";
    private const string DnsA = "s3worker-0123456789abcdef";
    private const string DnsB = "s3worker-fedcba9876543210";
    private const string Follower = "http://follower:2379";
    private const string Leader = "http://leader:2379";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("api-tls-unit");
    private static readonly ApiTlsCaMaterial CaMaterial = new(Ca.CaPem, Ca.CaKeyPem);
    private static readonly IReadOnlyList<WorkerContainerInfo> Containers =
    [
        new(InstanceA, DnsA),
        new(InstanceB, DnsB),
    ];

    [Fact]
    public async Task GenerateAsync_IssuesSeparateCertPerContainer_WithOwnDnsNameCnAndSan()
    {
        var gateway = CreateGateway();
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var result = await issuer.GenerateAsync(Type, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var batch = result.Value;
        batch.Type.Should().Be(Type);
        batch.Generated.Should().BeTrue();
        batch.Items.Select(i => i.Instance).Should().Equal(InstanceA, InstanceB);
        batch.Items.Should().OnlyContain(i => i.Generated && i.UpdatedUnix > 0);
        gateway.TxnCalls.Should().NotBeEmpty();
        gateway.TxnCalls.Should().OnlyContain(c => c.Endpoint == Leader);
        gateway.TxnCalls.Should().OnlyContain(c => c.Request.Compare.All(x => x.Target == TxnTarget.Version));

        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);
        var expected = new Dictionary<string, string> { [InstanceA] = DnsA, [InstanceB] = DnsB };
        foreach (var (instance, dns) in expected)
        {
            var key = EtcdDomainKeys.WorkerServerCertKey(Type, instance);
            gateway.Store.Should().ContainKey(key);
            var raw = gateway.Store[key];
            raw.Should().NotContain("client_ca_key_pem");
            raw.Should().NotContain(Ca.CaKeyPem);
            var material = ApiTlsJson.ParseWorkerServer(raw);
            material.Should().NotBeNull();
            material!.UpdatedBy.Should().Be("etcdnode");
            material.UpdatedUnix.Should().Be(batch.Items.Single(i => i.Instance == instance).UpdatedUnix);

            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            cert.Subject.Should().Be($"CN={dns}");
            cert.Extensions.OfType<X509SubjectAlternativeNameExtension>()
                .SelectMany(e => e.EnumerateDnsNames())
                .Should().Equal(dns);
            ApiTlsValidator.IsWorkerServer(cert, ca, dns, Now).Should().BeTrue();
            ApiTlsValidator.IsWorkerServer(cert, ca, expected.Single(p => p.Key != instance).Value, Now)
                .Should().BeFalse();
            ApiTlsValidator.IsClient(cert, ca, Now).Should().BeFalse();
        }
    }

    [Fact]
    public async Task GenerateAsync_AllValidCerts_AreIdempotent()
    {
        var gateway = CreateGateway();
        StoreValidCert(gateway, InstanceA, DnsA, 1000);
        StoreValidCert(gateway, InstanceB, DnsB, 2000);
        var before = new Dictionary<string, string>(gateway.Store);
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var result = await issuer.GenerateAsync(Type, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Generated.Should().BeFalse();
        result.Value.Items.Should().OnlyContain(i => !i.Generated);
        result.Value.Items.Single(i => i.Instance == InstanceA).UpdatedUnix.Should().Be(1000);
        result.Value.Items.Single(i => i.Instance == InstanceB).UpdatedUnix.Should().Be(2000);
        gateway.Store.Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task GenerateAsync_OneMissingOrInvalidCert_ReissuesOnlyThatContainer()
    {
        var gateway = CreateGateway();
        StoreValidCert(gateway, InstanceA, DnsA, 1000);
        StoreValidCert(gateway, InstanceB, DnsB, 2000);
        var keyA = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA);
        var keyB = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceB);
        var originalA = gateway.Store[keyA];
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        // Сначала портим серт inst-b (чужой CA), затем проверяем точечный перевыпуск.
        var foreign = TestPki.GenerateCa("foreign");
        var (foreignCert, foreignKey) = ApiTlsCertificateFactory.IssueWorkerServer(
            new ApiTlsCaMaterial(foreign.CaPem, foreign.CaKeyPem), DnsB, Now);
        var foreignJson = ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(foreignCert, foreignKey, 2000, "etcdnode"));
        gateway.Store[keyB] = foreignJson;

        var result = await issuer.GenerateAsync(Type, CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value.Generated.Should().BeTrue();
        result.Value.Items.Single(i => i.Instance == InstanceA).Generated.Should().BeFalse();
        result.Value.Items.Single(i => i.Instance == InstanceB).Generated.Should().BeTrue();
        gateway.Store[keyA].Should().Be(originalA);
        gateway.Store[keyB].Should().NotBe(foreignJson);
        var reissued = ApiTlsJson.ParseWorkerServer(gateway.Store[keyB]);
        reissued.Should().NotBeNull();
        reissued!.UpdatedUnix.Should().BeGreaterThan(2000);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);
        using var cert = X509Certificate2.CreateFromPem(reissued.CertPem, reissued.KeyPem);
        ApiTlsValidator.IsWorkerServer(cert, ca, DnsB, Now).Should().BeTrue();

        // Отказ записи второго ключа не меняет существующую запись и возвращает Failed.
        gateway.Store[keyB] = foreignJson;
        gateway.TxnHandler = (_, _, _) => Result<TxnResult>.Failed(new ApplicationException("txn failed"));
        var failed = await issuer.GenerateAsync(Type, CancellationToken.None);
        failed.IsSuccess.Should().BeFalse();
        gateway.Store[keyB].Should().Be(foreignJson);
    }

    [Fact]
    public async Task GenerateAsync_EtcdLeaderUnknown_FailsWithoutTxn()
    {
        var gateway = CreateGateway();
        gateway.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, null, null, null, null));
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var result = await issuer.GenerateAsync(Type, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("etcd has no leader");
        gateway.TxnCalls.Should().BeEmpty();
        gateway.Store.Keys.Should().NotContain(EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA));
    }

    [Fact]
    public async Task GenerateAsync_NoClientCaKey_FailsWithoutSecretInLog()
    {
        var gateway = CreateGateway(withCaKey: false);
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var result = await issuer.GenerateAsync(Type, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<WorkerServerCertMissingCaException>();
        gateway.Store.Keys.Should().NotContain(EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA));
        gateway.Store.Keys.Should().NotContain(EtcdDomainKeys.WorkerServerCertKey(Type, InstanceB));
        var logs = string.Join("\n", logger.Messages);
        logs.Should().NotContain("PRIVATE KEY");
        logs.Should().NotContain(Ca.CaKeyPem[30..80]);
    }

    [Fact]
    public async Task GetStateAsync_PerContainerGeneratedAndUpdatedUnix()
    {
        var gateway = CreateGateway();
        StoreValidCert(gateway, InstanceA, DnsA, 1234567);
        gateway.Store[EtcdDomainKeys.WorkerServerCertKey(Type, InstanceB)] = "{broken";
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var partial = await issuer.GetStateAsync(Type, CancellationToken.None);
        partial.IsSuccess.Should().BeTrue();
        partial.Value.Generated.Should().BeFalse();
        partial.Value.Items.Should().Equal(
            new WorkerServerCertItem(InstanceA, true, 1234567),
            new WorkerServerCertItem(InstanceB, false, null));

        StoreValidCert(gateway, InstanceB, DnsB, 7654321);
        var full = await issuer.GetStateAsync(Type, CancellationToken.None);
        full.IsSuccess.Should().BeTrue();
        full.Value.Generated.Should().BeTrue();
        full.Value.Items.Should().OnlyContain(i => i.Generated && i.UpdatedUnix > 0);

        gateway.GetError = new ApplicationException("etcd get failed");
        var failed = await issuer.GetStateAsync(Type, CancellationToken.None);
        failed.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task GetStateAsync_EmptyContainerList_ReturnsGeneratedTrue()
    {
        var gateway = CreateGateway();
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, []);

        var state = await issuer.GetStateAsync(Type, CancellationToken.None);
        state.IsSuccess.Should().BeTrue();
        state.Value.Should().Be(new WorkerServerCertBatch(Type, true, []));

        var generated = await issuer.GenerateAsync(Type, CancellationToken.None);
        generated.IsSuccess.Should().BeTrue();
        generated.Value.Should().Be(new WorkerServerCertBatch(Type, false, []));
    }

    [Fact]
    public async Task GetStateAsync_NonIntegerUpdatedUnix_IsToleratedWithoutException()
    {
        var gateway = CreateGateway();
        var keyA = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA);
        var keyB = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceB);
        var (certA, keyPemA) = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, DnsA, Now);
        var (certB, keyPemB) = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, DnsB, Now);
        gateway.Store[keyA] = ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(certA, keyPemA, 123, "etcdnode"))
            .Replace("\"updated_unix\":123", "\"updated_unix\":1.5", StringComparison.Ordinal);
        gateway.Store[keyB] = ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(certB, keyPemB, 123, "etcdnode"))
            .Replace("\"updated_unix\":123", "\"updated_unix\":1e30", StringComparison.Ordinal);
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        // Парсер толерантен к нецелому/слишком большому updated_unix (FormatException не вылетает).
        ApiTlsJson.ParseWorkerServer(gateway.Store[keyA])!.UpdatedUnix.Should().Be(0);
        ApiTlsJson.ParseWorkerServer(gateway.Store[keyB])!.UpdatedUnix.Should().Be(0);

        var state = await issuer.GetStateAsync(Type, CancellationToken.None);
        state.IsSuccess.Should().BeTrue();
        state.Value.Generated.Should().BeTrue();
        state.Value.Items.Should().Equal(
            new WorkerServerCertItem(InstanceA, true, 0),
            new WorkerServerCertItem(InstanceB, true, 0));

        var generated = await issuer.GenerateAsync(Type, CancellationToken.None);
        generated.IsSuccess.Should().BeTrue();
        generated.Value.Generated.Should().BeFalse();
        generated.Value.Items.Should().OnlyContain(i => !i.Generated && i.UpdatedUnix == 0);
    }

    [Fact]
    public async Task IssueForWorkerAsync_MissingKey_SelfIssuesAtomicallyAndReturnsReadFromEtcd()
    {
        var gateway = CreateGateway();
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);
        var key = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA);

        var result = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var issued = result.Value;
        issued.Type.Should().Be(Type);
        issued.Instance.Should().Be(InstanceA);
        issued.CaPem.Should().Be(Ca.CaPem);
        issued.UpdatedUnix.Should().BeGreaterThan(0);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);
        using var cert = X509Certificate2.CreateFromPem(issued.CertPem, issued.KeyPem);
        ApiTlsValidator.IsWorkerServer(cert, ca, DnsA, Now).Should().BeTrue();

        gateway.TxnCalls.Should().ContainSingle();
        gateway.TxnCalls[0].Endpoint.Should().Be(Leader);
        gateway.TxnCalls[0].Request.Compare.Should().ContainSingle()
            .Which.Should().Be(TxnCompare.NotExists(key));
        gateway.TxnCalls[0].Request.Success.Should().ContainSingle()
            .Which.Should().BeOfType<TxnOp.Put>().Which.Key.Should().Be(key);
        gateway.GetCalls.Should().Contain((Leader, key));
        gateway.Store[key].Should().Be(
            ((TxnOp.Put)gateway.TxnCalls[0].Request.Success[0]).Value);
        gateway.Store[key].Should().NotContain("client_ca_key_pem");
        result.ToString().Should().NotContain("client_ca_key_pem");
        result.ToString().Should().NotContain(Ca.CaKeyPem);
        string.Join("\n", logger.Messages).Should().NotContain("PRIVATE KEY");
    }

    [Fact]
    public async Task IssueForWorkerAsync_ConcurrentIssuerLostTxn_ReturnsValidatedCertFromEtcd()
    {
        var gateway = CreateGateway();
        var key = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA);
        // Параллельный выпуск уже записал валидный ключ, когда наш txn проиграл сравнение.
        var (parallelCert, parallelKey) = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, DnsA, Now);
        var parallelMaterial = new ApiTlsWorkerServerMaterial(parallelCert, parallelKey, 5555, "etcdnode");
        var parallelJson = ApiTlsJson.SerializeWorkerServer(parallelMaterial);
        gateway.TxnHandler = (_, _, _) =>
        {
            gateway.Store[key] = parallelJson;
            return Result<TxnResult>.Success(new TxnResult(false));
        };
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var valid = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        valid.IsSuccess.Should().BeTrue();
        valid.Value.CertPem.Should().Be(parallelMaterial.CertPem);
        valid.Value.UpdatedUnix.Should().Be(5555);
        gateway.TxnCalls.Should().ContainSingle()
            .Which.Request.Compare.Should().ContainSingle()
            .Which.Should().Be(TxnCompare.NotExists(key));
        gateway.Store[key].Should().Be(parallelJson);
        gateway.GetCalls.Should().Contain((Leader, key));
        string.Join("\n", logger.Messages).Should().NotContain("PRIVATE KEY");
        string.Join("\n", logger.Messages).Should().NotContain("BEGIN CERTIFICATE");

        // Прочитанный из etcd невалидный серт не отдаётся (503).
        gateway.TxnHandler = (_, _, _) => Result<TxnResult>.Success(new TxnResult(false));
        gateway.Store[key] = "{broken";
        var invalid = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        invalid.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task IssueForWorkerAsync_ExistingInvalidKey_ReissuesWithModRevisionCompare()
    {
        var gateway = CreateGateway();
        gateway.Revision = 17;
        var key = EtcdDomainKeys.WorkerServerCertKey(Type, InstanceA);
        // Сердцевина INVALID: чужое DNS-имя.
        StoreValidCert(gateway, InstanceA, DnsB, 1000);
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var result = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        gateway.TxnCalls.Should().ContainSingle();
        gateway.TxnCalls[0].Endpoint.Should().Be(Leader);
        gateway.TxnCalls[0].Request.Compare.Should().ContainSingle()
            .Which.Should().Be(TxnCompare.ModRevisionEqual(key, 17));
        gateway.TxnCalls[0].Request.Success.Should().ContainSingle()
            .Which.Should().BeOfType<TxnOp.Put>().Which.Key.Should().Be(key);
        using var ca = X509Certificate2.CreateFromPem(Ca.CaPem);
        using var cert = X509Certificate2.CreateFromPem(result.Value.CertPem, result.Value.KeyPem);
        ApiTlsValidator.IsWorkerServer(cert, ca, DnsA, Now).Should().BeTrue();
        result.Value.UpdatedUnix.Should().BeGreaterThan(1000);
        gateway.GetCalls.Should().Contain((Leader, key));

        // Проигрыш сравнения ModRevisionEqual: параллельный выпуск записал валидный
        // серт, наш txn вернул Succeeded=false — отдаётся прочитанный из etcd материал
        // параллельного серта без повторного TxnAsync.
        StoreValidCert(gateway, InstanceA, DnsB, 1000);
        var validParallel = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, DnsA, Now);
        var parallelJson = ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(validParallel.CertPem, validParallel.KeyPem, 8888, "etcdnode"));
        gateway.TxnHandler = (_, _, _) =>
        {
            gateway.Store[key] = parallelJson;
            return Result<TxnResult>.Success(new TxnResult(false));
        };
        // Ключ остаётся INVALID (чужой DNS) — ветка перевыпуска обязательно входит в txn.
        var lost = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        lost.IsSuccess.Should().BeTrue();
        lost.Value.CertPem.Should().Be(validParallel.CertPem);
        lost.Value.KeyPem.Should().Be(validParallel.KeyPem);
        lost.Value.UpdatedUnix.Should().Be(8888);
        gateway.Store[key].Should().Be(parallelJson);
        // Ровно один txn на проигрыш сравнения (без повторного TxnAsync).
        gateway.TxnCalls.Should().HaveCount(2);
        gateway.TxnCalls[1].Request.Compare.Should().ContainSingle()
            .Which.Should().Be(TxnCompare.ModRevisionEqual(key, 17));

        // Прочитанный из etcd невалидный серт не выдаётся.
        gateway.TxnHandler = (_, _, _) => Result<TxnResult>.Success(new TxnResult(false));
        gateway.Store[key] = "{broken";
        var invalid = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        invalid.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task IssueForWorkerAsync_UnknownInstance_FailsWithoutKey()
    {
        var gateway = CreateGateway();
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        var result = await issuer.IssueForWorkerAsync(Type, "unknown-instance", CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        gateway.TxnCalls.Should().BeEmpty();
        gateway.Store.Keys.Should().NotContain(EtcdDomainKeys.WorkerServerCertKey(Type, "unknown-instance"));
    }

    [Fact]
    public async Task IssueForWorkerAsync_EtcdUnavailable_ReturnsFailed()
    {
        var gateway = CreateGateway();
        using var logger = new CapturingLogger<WorkerServerCertIssuer>();
        var issuer = CreateIssuer(gateway, logger, Containers);

        gateway.StatusHandler = _ => Result<EtcdStatusPayload>.Failed(new ApplicationException("status failed"));
        var noStatus = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        noStatus.IsSuccess.Should().BeFalse();

        gateway.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, 42, null, null, null));
        gateway.MemberListError = new ApplicationException("member list failed");
        var noMembers = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        noMembers.IsSuccess.Should().BeFalse();

        gateway.MemberListError = null;
        gateway.GetError = new ApplicationException("get failed");
        var getFailed = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        getFailed.IsSuccess.Should().BeFalse();

        gateway.GetError = null;
        gateway.TxnHandler = (_, _, _) => Result<TxnResult>.Failed(new ApplicationException("txn failed"));
        var txnFailed = await issuer.IssueForWorkerAsync(Type, InstanceA, CancellationToken.None);
        txnFailed.IsSuccess.Should().BeFalse();
        gateway.TxnCalls.Should().ContainSingle();
    }

    private static ControllableEtcdGateway CreateGateway(bool withCaKey = true)
        => new(Ca.CaPem, withCaKey ? Ca.CaKeyPem : null, Now);

    private static WorkerServerCertIssuer CreateIssuer(
        ControllableEtcdGateway gateway,
        CapturingLogger<WorkerServerCertIssuer> logger,
        IReadOnlyList<WorkerContainerInfo> containers)
        => new(gateway, [Follower], (_, _) => Task.FromResult(Result<IReadOnlyList<WorkerContainerInfo>>.Success(containers)),
            new FakeTimeProvider(Now), logger);

    private static void StoreValidCert(ControllableEtcdGateway gateway, string instance, string dns, long updatedUnix)
    {
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueWorkerServer(CaMaterial, dns, Now);
        gateway.Store[EtcdDomainKeys.WorkerServerCertKey(Type, instance)] = ApiTlsJson.SerializeWorkerServer(
            new ApiTlsWorkerServerMaterial(certPem, keyPem, updatedUnix, "etcdnode"));
    }

    // Фейк шлюза etcd: хранилище, ревизия и отказы — из FakeEtcdGateway,
    // дополнительно записывает адреса txn/get и позволяет управлять исходом txn.
    private sealed class ControllableEtcdGateway : IEtcdGateway
    {
        private readonly FakeEtcdGateway _inner = new(new Dictionary<string, string>());

        public ControllableEtcdGateway(string caPem, string? caKeyPem, DateTimeOffset now)
        {
            _inner.Store[EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
                new ApiTlsServerMaterial("CERT", "KEY", caPem, caKeyPem, now.ToUnixTimeSeconds(), "seed"));
            _inner.StatusHandler = _ => Result<EtcdStatusPayload>.Success(new(null, null, 42, null, null, null));
            _inner.Members.Add(new EtcdMember(42, "leader", [], [Leader]));
        }

        public Dictionary<string, string> Store => _inner.Store;
        public HashSet<string> FailPutKeys => _inner.FailPutKeys;
        public List<EtcdMember> Members => _inner.Members;
        public Exception? GetError { get => _inner.GetError; set => _inner.GetError = value; }
        public Exception? MemberListError { get => _inner.MemberListError; set => _inner.MemberListError = value; }
        public Func<string, Result<EtcdStatusPayload>>? StatusHandler
        {
            get => _inner.StatusHandler;
            set => _inner.StatusHandler = value;
        }
        public ulong Revision { get => _inner.Revision; set => _inner.Revision = value; }
        public List<(string Endpoint, TxnRequest Request)> TxnCalls { get; } = [];
        public List<(string Endpoint, string Key)> GetCalls { get; } = [];
        public Func<string, TxnRequest, CancellationToken, Result<TxnResult>>? TxnHandler { get; set; }

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        {
            GetCalls.Add((endpoint, key));
            return _inner.GetAsync(endpoint, key, ct);
        }

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        {
            TxnCalls.Add((endpoint, req));
            return TxnHandler is { } handler
                ? Task.FromResult(handler(endpoint, req, ct))
                : _inner.TxnAsync(endpoint, req, ct);
        }

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => _inner.StatusAsync(endpoint, ct);

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => _inner.MemberListAsync(endpoint, ct);

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => _inner.RangeAsync(endpoint, prefix, ct);

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
            => _inner.PutAsync(endpoint, key, value, lease, ct);

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => _inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => _inner.LeaseGrantAsync(endpoint, ttlSec, ct);

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => _inner.LeaseRevokeAsync(endpoint, lease, ct);

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => _inner.LeaseKeepaliveAsync(endpoint, lease, ct);

        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => _inner.SnapshotSaveAsync(endpoint, ct);

        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => _inner.AlarmAsync(endpoint, ct);

        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => _inner.CompactAsync(endpoint, revision, ct);

        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => _inner.DefragmentAsync(endpoint, ct);
    }
}
