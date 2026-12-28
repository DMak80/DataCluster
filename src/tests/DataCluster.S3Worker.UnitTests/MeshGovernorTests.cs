using System.Net;
using System.Text.Json;
using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// G1–G3: deny-доведение и сверка target-записей (arch/s3worker/05-mesh-governance.md,
// processes/g-mesh-governance.md). Факт админ-грани подменяется фейком,
// домен и клэймы идут через реальный SettingsRepository и канал 3.
public sealed class MeshGovernorTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string Cluster = "demo";
    private const string Worker = "worker-a";
    private const string ClaimKey = "/s3worker/claims/demo";
    private const string WorkKey = "/s3worker/work/demo";
    private const string PortAllocKey = "/s3worker/portalloc/demo";
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeAdmin : IOwnS3AdminClient
    {
        public Dictionary<string, List<string>> Statuses { get; } = new(StringComparer.Ordinal);
        public List<(string Dns, IReadOnlyList<DenyReplaceEntry> Entries, ClusterIssuedPki Orchestrator,
            ClusterCaMaterial Ca)> DenyCalls { get; } = [];
        public List<(string Dns, string Endpoint)> JoinCalls { get; } = [];
        public List<(string Dns, string Target)> DeleteCalls { get; } = [];
        public List<string> StatusCalls { get; } = [];
        public Func<string, IReadOnlyList<DenyReplaceEntry>, Result>? OnReplaceDenylist { get; set; }
        public Func<string, string, Result>? OnJoin { get; set; }
        public Func<string, string, Result>? OnDeleteTarget { get; set; }

        public Task<Result<ReplicationStatus>> StatusAsync(
            string dns, ClusterSecrets secrets, CancellationToken ct = default)
        {
            StatusCalls.Add(dns);
            var names = Statuses.TryGetValue(dns, out var list) ? list : [];
            return Task.FromResult(Result<ReplicationStatus>.Success(
                new ReplicationStatus(true, names.Select(n => new ReplicationNeighbor(n)).ToArray())));
        }

        public Task<Result> JoinAsync(string dns, string endpoint, ClusterSecrets secrets, CancellationToken ct = default)
        {
            JoinCalls.Add((dns, endpoint));
            if (OnJoin is not null)
                return Task.FromResult(OnJoin(dns, endpoint));

            var otherDns = endpoint.Replace("http://", string.Empty).Replace(":9000", string.Empty);
            var other = NameOf(otherDns);
            Add(Statuses, dns, other);
            Add(Statuses, otherDns, NameOf(dns));
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteTargetAsync(
            string dns, string targetName, ClusterSecrets secrets, CancellationToken ct = default)
        {
            DeleteCalls.Add((dns, targetName));
            if (OnDeleteTarget is not null)
                return Task.FromResult(OnDeleteTarget(dns, targetName));
            // Как OwnS3 ReplicationAdminHandlers.HandleDeleteTargetAsync: неизвестное имя → 404.
            if (!Statuses.TryGetValue(dns, out var list) || !list.Contains(targetName, StringComparer.Ordinal))
                return Task.FromResult(Result.Failed(new OwnS3AdminException(
                    HttpMethod.Delete, $"/admin/replication/targets/{targetName}", HttpStatusCode.NotFound)));
            list.Remove(targetName);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ReplaceDenylistAsync(
            string dns, IReadOnlyList<DenyReplaceEntry> entries,
            ClusterIssuedPki orchestrator, ClusterCaMaterial ca, CancellationToken ct = default)
        {
            DenyCalls.Add((dns, entries, orchestrator, ca));
            return Task.FromResult(OnReplaceDenylist is null
                ? Result.Success()
                : OnReplaceDenylist(dns, entries));
        }

        public Task<Result<ProbeReport>> ProbeAsync(
            string dns, ClusterSecrets secrets, CancellationToken ct = default)
            => Task.FromResult(Result<ProbeReport>.Failed(new ApplicationException("unused")));

        public Task<Result<SyncReportPage>> SyncReportAsync(
            string dns, string bucket, string? marker, ClusterSecrets secrets, CancellationToken ct = default)
            => Task.FromResult(Result<SyncReportPage>.Failed(new ApplicationException("unused")));

        public Task<Result<IReadOnlyList<BucketEntry>>> ListBucketEntriesAsync(
            string dns, string bucket, ClusterSecrets secrets, CancellationToken ct = default)
            => Task.FromResult(Result<IReadOnlyList<BucketEntry>>.Failed(new ApplicationException("unused")));

        private static string NameOf(string dns) => dns.StartsWith("s3w-demo-", StringComparison.Ordinal)
            ? dns["s3w-demo-".Length..]
            : dns;

        private static void Add(Dictionary<string, List<string>> statuses, string dns, string name)
        {
            if (!statuses.TryGetValue(dns, out var list))
                statuses[dns] = list = [];
            if (!list.Contains(name, StringComparer.Ordinal))
                list.Add(name);
        }
    }

    private static MeshRig CreateRig(
        string[] instances,
        string? links = null,
        string? denylist = null,
        IReadOnlyDictionary<string, string>? states = null,
        bool includeCa = true)
    {
        var store = new SettingsStoreHandler();
        var repository = new SettingsRepository(new HttpClient(store), BaseUrl);
        var clock = new MutableClock(Now);
        var claims = new ClusterClaims(repository);
        var pki = new PkiStore(repository, clock);
        var admin = new FakeAdmin();

        store.Values[ClaimKey] = $$"""{"instance":"{{Worker}}","since_unix":{{Now.ToUnixTimeSeconds()}}}""";
        store.Values["/s3/clusters/demo/config"] =
            $$"""{"platform":"owns3","nodes":{{instances.Length}},"created_unix":1000}""";
        store.Values["/s3/clusters/demo/secrets"] =
            """{"root_user":"s3w-demo-root","root_password":"root-secret-value"}""";
        if (links is not null)
            store.Values["/s3/clusters/demo/links"] = links;
        if (denylist is not null)
            store.Values["/s3/clusters/demo/denylist"] = denylist;

        var portalloc = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var name in instances)
        {
            var state = states is not null && states.TryGetValue(name, out var s) ? s : "RUNNING";
            store.Values[$"/s3/clusters/demo/nodes/{name}/state"] = JsonSerializer.Serialize(state);
            portalloc[name] = new { dns = $"s3w-demo-{name}", s3 = 9000 };
        }
        store.Values[PortAllocKey] = JsonSerializer.Serialize(portalloc);

        if (includeCa)
        {
            var ca = pki.EnsureClusterPkiAsync(Cluster, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            foreach (var name in instances)
                pki.EnsureNodePkiAsync(Cluster, name, ca.Value, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }

        return new MeshRig(store, repository, claims, pki, admin, clock);
    }

    private sealed class MeshRig(
        SettingsStoreHandler store,
        SettingsRepository repository,
        ClusterClaims claims,
        PkiStore pki,
        FakeAdmin admin,
        MutableClock clock)
    {
        public SettingsStoreHandler Store { get; } = store;
        public SettingsRepository Repository { get; } = repository;
        public ClusterClaims Claims { get; } = claims;
        public PkiStore Pki { get; } = pki;
        public FakeAdmin Admin { get; } = admin;
        public MutableClock Clock { get; } = clock;
        public MeshGovernor Governor { get; } = new(repository, claims, pki, admin, Worker, clock);
    }

    private static WorkJournalRecord Journal(MeshRig rig)
    {
        rig.Store.Values.TryGetValue(WorkKey, out var raw).Should().BeTrue("журнал фазы должен быть записан");
        return DomainValidation.TryParseWorkJournal(raw!).Throw().Value;
    }

    [Fact]
    public async Task G1_DenyReplacedOnAllRunningExceptDenied()
    {
        var rig = CreateRig(["e1", "e2", "e3"], denylist: """["e3"]""");

        var first = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        var second = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        var idle = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        idle.IsSuccess.Should().BeTrue(idle.Error?.Message);
        rig.Admin.DenyCalls.Select(c => c.Dns).Should().Equal(
            ["s3w-demo-e1", "s3w-demo-e2"],
            "отозванному e3 собственный список отзывов не нужен");
        rig.Admin.DenyCalls.Should().OnlyContain(c => c.Entries.Count == 1 && c.Entries[0].Name == "e3");
        rig.Admin.JoinCalls.Should().BeEmpty();
        rig.Governor.DrainCounts()["accepted"].Should().Be(2);
        Journal(rig).Op.Should().Be("mesh-governance");
        Journal(rig).Phase.Should().Be("idle");

        // allow: denylist → [] рассылает {entries:[]} всем RUNNING и снимает отзывы.
        rig.Store.Values["/s3/clusters/demo/denylist"] = "[]";
        rig.Admin.DenyCalls.Clear();
        for (var i = 0; i < 4; i++)
        {
            var step = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
            step.IsSuccess.Should().BeTrue(step.Error?.Message);
        }
        rig.Admin.DenyCalls.Select(c => c.Dns).Should().Equal(
            "s3w-demo-e1", "s3w-demo-e2", "s3w-demo-e3");
        rig.Admin.DenyCalls.Should().OnlyContain(c => c.Entries.Count == 0);
        rig.Governor.DrainCounts()["accepted"].Should().Be(5);
    }

    [Fact]
    public async Task G1_UsesOrchestratorCertificateAndPkiPublicKeys()
    {
        var rig = CreateRig(["e1", "e2"], denylist: """["e2"]""");
        var expectedOrch = (await rig.Pki.TryReadOrchestratorPkiAsync(Cluster, CancellationToken.None))
            .Throw().Value!;
        var expectedCa = (await rig.Pki.TryReadCaAsync(Cluster, CancellationToken.None))
            .Throw().Value!;
        var nodePki = (await rig.Pki.TryReadNodePkiAsync(Cluster, "e2", CancellationToken.None))
            .Throw().Value!;
        var expectedPublicKey = OwnS3PeerPki.PeerCertificate.FromJson(nodePki.CertificateJson).PublicKeyPem;

        var result = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Admin.DenyCalls.Should().ContainSingle();
        var call = rig.Admin.DenyCalls[0];
        call.Orchestrator.Should().Be(expectedOrch);
        call.Ca.Should().Be(expectedCa);
        call.Entries.Should().ContainSingle().Which.Should().Be(new DenyReplaceEntry("e2", expectedPublicKey));
        call.Entries[0].PublicKeyPem.Should().NotBe("e2").And.NotContain("PRIVATE KEY");

        // Отсутствие pki/ca при непустом denylist — отказ без перевыпуска доверенного домена.
        var broken = CreateRig(["e1", "e2"], denylist: """["e2"]""");
        broken.Store.Values.Remove("/s3/clusters/demo/pki/ca");
        broken.Store.Values.Remove("/s3/clusters/demo/pki/orchestrator");
        var failed = await broken.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        failed.IsSuccess.Should().BeFalse();
        broken.Admin.DenyCalls.Should().BeEmpty();
        broken.Store.Values.Should().NotContainKey("/s3/clusters/demo/pki/ca")
            .And.NotContainKey("/s3/clusters/demo/pki/orchestrator");
        Journal(broken).LastError.Should().NotBeNullOrEmpty().And.NotContain("PRIVATE KEY");

        // denylist с несуществующим именем: отказ без частичной записи и без подмены PEM.
        var ghost = CreateRig(["e1", "e2"], denylist: """["e1","ghost"]""");
        var ghostResult = await ghost.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        ghostResult.IsSuccess.Should().BeFalse();
        ghost.Admin.DenyCalls.Should().BeEmpty();
        Journal(ghost).LastError.Should().Contain("ghost").And.NotContain("PRIVATE KEY");
    }

    [Fact]
    public async Task G1_TransientErrorDoesNotPartialWrite()
    {
        var rig = CreateRig(["e1", "e2", "e3"], denylist: """["e2"]""",
            links: """[{"a":"e1","b":"e3"}]""");
        rig.Admin.OnReplaceDenylist = (_, _) => Result.Failed(
            new OwnS3AdminException(HttpMethod.Put, "/replication/denylist", HttpStatusCode.BadGateway));

        var failed = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        failed.IsSuccess.Should().BeFalse();
        rig.Admin.DenyCalls.Should().ContainSingle();
        rig.Admin.StatusCalls.Should().BeEmpty("G2 не выполняется после transient-отказа G1");
        rig.Admin.JoinCalls.Should().BeEmpty();
        rig.Admin.DeleteCalls.Should().BeEmpty();
        rig.Governor.DrainCounts()["accepted"].Should().Be(0);
        Journal(rig).LastError.Should().Contain("502")
            .And.NotContain("root-secret-value").And.NotContain("PRIVATE KEY");

        rig.Admin.OnReplaceDenylist = null;
        var retry = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        retry.IsSuccess.Should().BeTrue(retry.Error?.Message);
        rig.Admin.DenyCalls.Select(c => c.Dns).Should().Equal(
            ["s3w-demo-e1", "s3w-demo-e1"],
            "retry начинается с того же инстанса");
        rig.Governor.DrainCounts()["accepted"].Should().Be(1);

        // Потеря клэйма посреди сверки: живая проверка прерывает тик до мутаций и журнала.
        var lost = CreateRig(["e1", "e2"], denylist: """["e2"]""");
        var claimReads = 0;
        lost.Store.BeforeRead = (_, prefix) =>
        {
            if (prefix == ClaimKey && ++claimReads == 2)
                lost.Store.Values[ClaimKey] =
                    $$"""{"instance":"worker-b","since_unix":{{Now.ToUnixTimeSeconds()}}}""";
        };
        var lostResult = await lost.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        lostResult.IsSuccess.Should().BeFalse();
        lost.Admin.DenyCalls.Should().BeEmpty();
        lost.Admin.StatusCalls.Should().BeEmpty();
        lost.Store.Values.Should().NotContainKey(WorkKey, "журнал без клэйма не пишется");
    }

    [Fact]
    public async Task G2_MissingLinkTriggersJoinWithDnsEndpoint()
    {
        var rig = CreateRig(["e1", "e2"], links: """[{"a":"e1","b":"e2"}]""");

        // Тики 1–2: G1 с пустым denylist на e1 и e2.
        for (var i = 0; i < 2; i++)
        {
            var deny = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
            deny.IsSuccess.Should().BeTrue(deny.Error?.Message);
        }
        rig.Admin.DenyCalls.Should().OnlyContain(c => c.Entries.Count == 0);
        var result = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Admin.JoinCalls.Should().ContainSingle().Which
            .Should().Be(("s3w-demo-e1", "http://s3w-demo-e2:9000"));
        rig.Governor.DrainCounts()["accepted"].Should().Be(3);
        Journal(rig).Op.Should().Be("mesh-governance");
    }

    [Fact]
    public async Task G2_JoinConflictDeletesConflictingTarget()
    {
        var rig = CreateRig(["e1", "e2"], links: """[{"a":"e1","b":"e2"}]""");
        // Конфликтная запись имени e1 с другим ключом лежит на принимающей стороне e2.
        rig.Admin.Statuses["s3w-demo-e2"] = ["e1"];
        for (var i = 0; i < 2; i++)
            (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        rig.Admin.OnJoin = (_, _) => Result.Failed(
            new OwnS3AdminException(HttpMethod.Post, "/admin/replication/join", HttpStatusCode.Conflict));

        var conflict = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        conflict.IsSuccess.Should().BeTrue(conflict.Error?.Message);
        rig.Admin.DeleteCalls.Should().Equal(("s3w-demo-e2", "e1"));
        rig.Governor.DrainCounts()["conflict"].Should().Be(1);
        rig.Governor.DrainCounts()["accepted"].Should().Be(2);

        // Transient 403 и 502 при join: отказ без частичной записи, ретрай тиком.
        foreach (var code in new[] { HttpStatusCode.Forbidden, HttpStatusCode.BadGateway })
        {
            var transient = CreateRig(["e1", "e2"], links: """[{"a":"e1","b":"e2"}]""");
            for (var i = 0; i < 2; i++)
                (await transient.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                    .IsSuccess.Should().BeTrue();
            transient.Admin.OnJoin = (_, _) => Result.Failed(
                new OwnS3AdminException(HttpMethod.Post, "/admin/replication/join", code));
            var failed = await transient.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            transient.Admin.DeleteCalls.Should().BeEmpty();
            transient.Governor.DrainCounts()["accepted"].Should().Be(2);
            Journal(transient).LastError.Should().Contain(((int)code).ToString());
        }

        rig.Admin.OnJoin = null;
        var retried = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        retried.IsSuccess.Should().BeTrue(retried.Error?.Message);
        rig.Admin.JoinCalls.Should().HaveCount(2);
        rig.Governor.DrainCounts()["accepted"].Should().Be(3);

        // 409 + исчезнувшая конфликтная запись (404): без фатального отказа, ретрай тиком.
        var vanished = CreateRig(["e1", "e2"], links: """[{"a":"e1","b":"e2"}]""");
        for (var i = 0; i < 2; i++)
            (await vanished.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                .IsSuccess.Should().BeTrue();
        vanished.Admin.Statuses["s3w-demo-e2"] = ["e1"];
        vanished.Admin.OnJoin = (_, _) => Result.Failed(
            new OwnS3AdminException(HttpMethod.Post, "/admin/replication/join", HttpStatusCode.Conflict));
        vanished.Admin.OnDeleteTarget = (_, _) => Result.Failed(
            new OwnS3AdminException(HttpMethod.Delete, "/admin/replication/targets/e1", HttpStatusCode.NotFound));
        var vanishedResult = await vanished.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        vanishedResult.IsSuccess.Should().BeTrue(vanishedResult.Error?.Message);
        vanished.Admin.DeleteCalls.Should().Equal(("s3w-demo-e2", "e1"));
        vanished.Governor.DrainCounts()["conflict"].Should().Be(1);
        vanished.Governor.DrainCounts()["cleaned"].Should().Be(0);
    }

    [Fact]
    public async Task G2_ExcessTargetDeletedOnBothSides()
    {
        var rig = CreateRig(["e1", "e2"]);
        rig.Admin.Statuses["s3w-demo-e1"] = ["e2"];
        rig.Admin.Statuses["s3w-demo-e2"] = ["e1"];

        for (var i = 0; i < 2; i++)
            (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                .IsSuccess.Should().BeTrue();
        var result = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        rig.Admin.DeleteCalls.Should().Equal(
            ("s3w-demo-e1", "e2"), ("s3w-demo-e2", "e1"));
        rig.Admin.JoinCalls.Should().BeEmpty();
        rig.Governor.DrainCounts()["cleaned"].Should().Be(2);

        var again = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        again.IsSuccess.Should().BeTrue(again.Error?.Message);
        rig.Admin.DeleteCalls.Should().HaveCount(2);
        Journal(rig).Phase.Should().Be("idle");

        // Односторонняя запись: второй delete не вызывается, ложного failed нет.
        var oneSided = CreateRig(["e1", "e2"]);
        oneSided.Admin.Statuses["s3w-demo-e1"] = ["e2"];
        for (var i = 0; i < 2; i++)
            (await oneSided.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                .IsSuccess.Should().BeTrue();
        var oneSidedResult = await oneSided.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        oneSidedResult.IsSuccess.Should().BeTrue(oneSidedResult.Error?.Message);
        oneSided.Admin.DeleteCalls.Should().Equal(("s3w-demo-e1", "e2"));
        oneSided.Governor.DrainCounts()["cleaned"].Should().Be(1);

        // 404 на первом или втором delete (устаревший факт) не считается фатальным отказом.
        foreach (var missingDns in new[] { "s3w-demo-e1", "s3w-demo-e2" })
        {
            var stale = CreateRig(["e1", "e2"]);
            stale.Admin.Statuses["s3w-demo-e1"] = ["e2"];
            stale.Admin.Statuses["s3w-demo-e2"] = ["e1"];
            for (var i = 0; i < 2; i++)
                (await stale.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                    .IsSuccess.Should().BeTrue();
            stale.Admin.OnDeleteTarget = (dns, _) => dns == missingDns
                ? Result.Failed(new OwnS3AdminException(
                    HttpMethod.Delete, "/admin/replication/targets", HttpStatusCode.NotFound))
                : Result.Success();
            var staleResult = await stale.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
            staleResult.IsSuccess.Should().BeTrue(staleResult.Error?.Message);
            stale.Admin.DeleteCalls.Should().Equal(
                ("s3w-demo-e1", "e2"), ("s3w-demo-e2", "e1"));
            stale.Governor.DrainCounts()["cleaned"].Should().Be(1);
        }
    }

    [Fact]
    public async Task G2_DenyNodeIsIsolated()
    {
        var rig = CreateRig(["e1", "e2", "e3"], denylist: """["e3"]""",
            links: """[{"a":"e1","b":"e2"},{"a":"e2","b":"e3"}]""");
        rig.Admin.Statuses["s3w-demo-e1"] = ["e3"];
        rig.Admin.Statuses["s3w-demo-e2"] = ["e3"];
        rig.Admin.Statuses["s3w-demo-e3"] = ["e1", "e2"];

        // Два тика G1 для e1 и e2, затем тики G2/G3: снос записей e3 и join e1↔e2.
        for (var i = 0; i < 6; i++)
        {
            var step = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
            step.IsSuccess.Should().BeTrue(step.Error?.Message);
        }

        rig.Admin.DenyCalls.Select(c => c.Dns).Should().Equal(
            ["s3w-demo-e1", "s3w-demo-e2"],
            "e3 исключён из G1");
        rig.Admin.JoinCalls.Should().NotContain(c => c.Endpoint.Contains("e3", StringComparison.Ordinal));
        rig.Admin.JoinCalls.Should().ContainSingle().Which
            .Should().Be(("s3w-demo-e1", "http://s3w-demo-e2:9000"));
        rig.Admin.DeleteCalls.Should().Equal(
            ("s3w-demo-e1", "e3"), ("s3w-demo-e3", "e1"),
            ("s3w-demo-e2", "e3"), ("s3w-demo-e3", "e2"));
        rig.Governor.DrainCounts()["cleaned"].Should().Be(4);
        Journal(rig).Phase.Should().Be("idle");
    }

    [Fact]
    public async Task G2_OnePairPerTick()
    {
        var rig = CreateRig(["e1", "e2", "e3"],
            links: """[{"a":"e1","b":"e2"},{"a":"e1","b":"e3"}]""");

        // Тики 1–3: G1 с пустым denylist — по одному инстансу за тик.
        for (var i = 0; i < 3; i++)
            (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                .IsSuccess.Should().BeTrue();

        var first = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        rig.Admin.JoinCalls.Should().ContainSingle().Which.Endpoint.Should().Be("http://s3w-demo-e2:9000");

        var second = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        rig.Admin.JoinCalls.Should().HaveCount(2);
        rig.Admin.JoinCalls[1].Endpoint.Should().Be("http://s3w-demo-e3:9000");

        var third = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        third.IsSuccess.Should().BeTrue(third.Error?.Message);
        rig.Admin.JoinCalls.Should().HaveCount(2);
        Journal(rig).Phase.Should().Be("idle");

        // Для лишних записей также одна пара за тик (снос с обеих сторон).
        var excess = CreateRig(["e1", "e2", "e3"]);
        excess.Admin.Statuses["s3w-demo-e1"] = ["e2", "e3"];
        excess.Admin.Statuses["s3w-demo-e2"] = ["e1"];
        excess.Admin.Statuses["s3w-demo-e3"] = ["e1"];
        for (var i = 0; i < 3; i++)
            (await excess.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                .IsSuccess.Should().BeTrue();
        var cleanFirst = await excess.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        cleanFirst.IsSuccess.Should().BeTrue(cleanFirst.Error?.Message);
        excess.Admin.DeleteCalls.Should().Equal(
            ("s3w-demo-e1", "e2"), ("s3w-demo-e2", "e1"));
        var cleanSecond = await excess.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
        cleanSecond.IsSuccess.Should().BeTrue(cleanSecond.Error?.Message);
        excess.Admin.DeleteCalls.Should().Equal(
            ("s3w-demo-e1", "e2"), ("s3w-demo-e2", "e1"),
            ("s3w-demo-e1", "e3"), ("s3w-demo-e3", "e1"));
    }

    [Fact]
    public async Task G2_WaitingJoinWhenPeerNotRunning()
    {
        var rig = CreateRig(["e1", "e2"], links: """[{"a":"e1","b":"e2"}]""",
            states: new Dictionary<string, string> { ["e2"] = "PROVISIONING" });

        // Тик 1: G1 с пустым denylist на e1.
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        var waiting = await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);

        waiting.IsSuccess.Should().BeTrue(waiting.Error?.Message);
        rig.Admin.JoinCalls.Should().BeEmpty();
        Journal(rig).Op.Should().Be("mesh-governance");
        Journal(rig).Phase.Should().Be("waiting-join");

        rig.Store.Values["/s3/clusters/demo/nodes/e2/state"] = "\"RUNNING\"";
        for (var i = 0; i < 3; i++)
            (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None))
                .IsSuccess.Should().BeTrue();
        rig.Admin.JoinCalls.Should().ContainSingle().Which
            .Should().Be(("s3w-demo-e1", "http://s3w-demo-e2:9000"));
    }

    [Fact]
    public async Task G3_JournalOpAndDrainCounts()
    {
        var rig = CreateRig(["e1", "e2", "e3"], denylist: """["e3"]""",
            links: """[{"a":"e1","b":"e2"}]""");
        rig.Admin.Statuses["s3w-demo-e1"] = ["e3"];
        rig.Admin.Statuses["s3w-demo-e3"] = ["e1"];

        // G1: по одному инстансу за тик.
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        Journal(rig).Phase.Should().Be("deny-replaced");
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();

        // G3/G2: лишняя запись отозванного e3 сносится с обеих сторон.
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        rig.Admin.DeleteCalls.Should().Equal(
            ("s3w-demo-e1", "e3"), ("s3w-demo-e3", "e1"));

        // 409 при join → конфликт и ретрай тиком.
        rig.Admin.OnJoin = (_, _) => Result.Failed(
            new OwnS3AdminException(HttpMethod.Post, "/admin/replication/join", HttpStatusCode.Conflict));
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        Journal(rig).Phase.Should().Be("conflict");

        rig.Admin.OnJoin = null;
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await rig.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None)).IsSuccess.Should().BeTrue();

        var counts = rig.Governor.DrainCounts();
        counts.Should().ContainKeys("accepted", "conflict", "cleaned");
        counts["accepted"].Should().Be(3);
        counts["conflict"].Should().Be(1);
        counts["cleaned"].Should().Be(2);
        var journal = Journal(rig);
        journal.Op.Should().Be("mesh-governance");
        journal.Phase.Should().Be("idle");
        journal.LastError.Should().BeNull();
        rig.Store.Values[WorkKey].Should().NotContain("root-secret-value").And.NotContain("PRIVATE KEY");

        // Битые декларации links / denylist: отказ до мутаций, диагностика без тела значения.
        foreach (var key in new[]
                 {
                     "/s3/clusters/demo/links",
                     "/s3/clusters/demo/denylist",
                 })
        {
            var broken = CreateRig(["e1", "e2"], links: """[{"a":"e1","b":"e2"}]""");
            broken.Store.Values[key] = "{broken-json";
            var failed = await broken.Governor.ConvergeActiveAsync(Cluster, CancellationToken.None);
            failed.IsSuccess.Should().BeFalse();
            failed.Error!.Message.Should().Contain("declaration is invalid");
            broken.Admin.DenyCalls.Should().BeEmpty();
            broken.Admin.StatusCalls.Should().BeEmpty();
            broken.Admin.JoinCalls.Should().BeEmpty();
            Journal(broken).Phase.Should().Be("failed");
            Journal(broken).LastError.Should().Contain("declaration is invalid")
                .And.NotContain("{broken-json");
        }
    }
}
