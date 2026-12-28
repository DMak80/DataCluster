using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class ClusterApiRoutesTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private static readonly (string AccessKey, string SecretKey) NoPair = ("", "");

    private sealed class Rig : IDisposable
    {
        public Stage4SettingsStore Store { get; } = new();
        public HttpClient Http { get; }
        public SettingsRepository Repo { get; }

        public Rig()
        {
            Http = new HttpClient(Store);
            Repo = new SettingsRepository(Http, BaseUrl);
        }

        public void Put(string key, string json)
        {
            Store.Values[key] = json;
            Store.Versions[key] = 1;
            Store.ModRevisions[key] = Store.Revision;
        }

        public void Dispose() => Http.Dispose();
    }

    private static CreateInstanceRequest Instance(
        string name = "east1",
        string placement = """{"docker_host":"local"}""",
        string resources = """{"cpu":"1","mem":"1Gi","disk":"10Gi"}""")
        => new(name,
            DomainJson.TryParse<PlacementSelector>(placement).Throw().Value,
            DomainJson.TryParse<NodeResources>(resources).Throw().Value);

    private static CreateClusterRequest Request(
        string name = "demo",
        string platform = "owns3",
        IReadOnlyList<CreateInstanceRequest>? instances = null,
        bool? etcdBackup = null)
        => new(name, platform, instances ?? [Instance()], etcdBackup);

    [Fact]
    public async Task Create_ValidCluster_WritesAtomicBatch()
    {
        using var rig = new Rig();
        var response = await ClusterApiRoutes.CreateAsync(
            Request(instances: [Instance("east1"), Instance("east2")]),
            rig.Repo, NoPair, CancellationToken.None);

        response.StatusCode.Should().Be(201);
        rig.Store.Writes.Should().Be(1, "вся заявка пишется одной атомарной батч-операцией");
        rig.Store.Values.Keys.Should().BeEquivalentTo(
        [
            "/s3/clusters/demo/config",
            "/s3/clusters/demo/nodes/east1/placement",
            "/s3/clusters/demo/nodes/east1/resources",
            "/s3/clusters/demo/nodes/east1/state",
            "/s3/clusters/demo/nodes/east2/placement",
            "/s3/clusters/demo/nodes/east2/resources",
            "/s3/clusters/demo/nodes/east2/state",
        ]);

        var config = DomainValidation.TryParseConfig(rig.Store.Values["/s3/clusters/demo/config"]!)
            .Throw().Value;
        config.Platform.Should().Be("owns3");
        config.Nodes.Should().Be(2);
        config.CreatedUnix.Should().BeGreaterThan(0);
        config.State.Should().Be("NOT_INITIALIZED");
        config.EtcdBackup.Should().BeNull();
        rig.Store.Values["/s3/clusters/demo/config"].Should().NotContain("etcd_backup");

        foreach (var name in new[] { "east1", "east2" })
        {
            DomainValidation.TryParseString(rig.Store.Values[$"/s3/clusters/demo/nodes/{name}/state"]!)
                .Throw().Value.Should().Be("NOT_INITIALIZED");
            DomainValidation.TryParsePlacement(rig.Store.Values[$"/s3/clusters/demo/nodes/{name}/placement"]!)
                .Throw().Value.Should().Be(new PlacementSelector(DockerHost: "local"));
            DomainValidation.TryParseResources(rig.Store.Values[$"/s3/clusters/demo/nodes/{name}/resources"]!)
                .Throw().Value.Should().Be(new NodeResources("1", "1Gi", "10Gi"));
        }

        // 0 инстансов — только config (arch/s3worker/07-api.md §1).
        using var empty = new Rig();
        var emptyResponse = await ClusterApiRoutes.CreateAsync(
            Request(instances: []), empty.Repo, NoPair, CancellationToken.None);
        emptyResponse.StatusCode.Should().Be(201);
        empty.Store.Writes.Should().Be(1);
        empty.Store.Values.Keys.Should().Equal("/s3/clusters/demo/config");
        DomainValidation.TryParseConfig(empty.Store.Values["/s3/clusters/demo/config"]!)
            .Throw().Value.Nodes.Should().Be(0);

        // etcd_backup фиксируется только при true.
        using var backup = new Rig();
        var backupResponse = await ClusterApiRoutes.CreateAsync(
            Request(etcdBackup: true), backup.Repo, ("ak", "sk"), CancellationToken.None);
        backupResponse.StatusCode.Should().Be(201);
        DomainValidation.TryParseConfig(backup.Store.Values["/s3/clusters/demo/config"]!)
            .Throw().Value.EtcdBackup.Should().BeTrue();
    }

    [Fact]
    public async Task Create_InvalidNameOrPlatform_400()
    {
        string[] badNames = ["", "Demo", "1abc", "a-b", "demo\n", new string('a', 64)];
        foreach (var name in badNames)
        {
            using var rig = new Rig();
            var response = await ClusterApiRoutes.CreateAsync(
                Request(name: name), rig.Repo, NoPair, CancellationToken.None);
            response.StatusCode.Should().Be(400, $"имя «{name}» недопустимо");
            rig.Store.Writes.Should().Be(0);
        }

        foreach (var platform in new[] { "", "minio", "ownS3", "OWN3" })
        {
            using var rig = new Rig();
            var response = await ClusterApiRoutes.CreateAsync(
                Request(platform: platform), rig.Repo, NoPair, CancellationToken.None);
            response.StatusCode.Should().Be(400);
            rig.Store.Writes.Should().Be(0);
        }

        (CreateInstanceRequest[] Instances, string Reason)[] badInstances =
        [
            ([Instance("east1"), Instance("east1")], "дубликат имени"),
            ([Instance("Bad-Name")], "невалидное имя инстанса"),
            ([Instance(placement: "{}")], "пустой placement"),
            ([Instance(resources: """{"cpu":"0.001","mem":"1Gi","disk":"1Gi"}""")], "cpu вне границ"),
        ];
        foreach (var (instances, reason) in badInstances)
        {
            using var rig = new Rig();
            var response = await ClusterApiRoutes.CreateAsync(
                Request(instances: instances), rig.Repo, NoPair, CancellationToken.None);
            response.StatusCode.Should().Be(400, reason);
            rig.Store.Writes.Should().Be(0);
        }
    }

    [Fact]
    public async Task Create_10Instances_400()
    {
        using var rig = new Rig();
        var ten = Enumerable.Range(0, 10).Select(i => Instance($"i{i}")).ToArray();
        var tooMany = await ClusterApiRoutes.CreateAsync(
            Request(instances: ten), rig.Repo, NoPair, CancellationToken.None);
        tooMany.StatusCode.Should().Be(400);
        rig.Store.Writes.Should().Be(0);

        using var okRig = new Rig();
        var nine = Enumerable.Range(0, 9).Select(i => Instance($"i{i}")).ToArray();
        var ok = await ClusterApiRoutes.CreateAsync(
            Request(instances: nine), okRig.Repo, NoPair, CancellationToken.None);
        ok.StatusCode.Should().Be(201);
        okRig.Store.Writes.Should().Be(1);
        DomainValidation.TryParseConfig(okRig.Store.Values["/s3/clusters/demo/config"]!)
            .Throw().Value.Nodes.Should().Be(9);
    }

    [Fact]
    public async Task Create_ExistingConfigOrEtcdBackupCollision_409()
    {
        using var sameName = new Rig();
        sameName.Put("/s3/clusters/demo/config",
            """{"platform":"owns3","nodes":1,"created_unix":1}""");
        var collision = await ClusterApiRoutes.CreateAsync(
            Request(), sameName.Repo, NoPair, CancellationToken.None);
        collision.StatusCode.Should().Be(409);
        sameName.Store.Writes.Should().Be(0);

        using var backupName = new Rig();
        backupName.Put("/s3/clusters/other/config",
            """{"platform":"owns3","nodes":1,"created_unix":1,"etcd_backup":true}""");
        var backupCollision = await ClusterApiRoutes.CreateAsync(
            Request(etcdBackup: true), backupName.Repo, ("ak", "sk"), CancellationToken.None);
        backupCollision.StatusCode.Should().Be(409);
        backupName.Store.Writes.Should().Be(0);

        // Отсутствие ключа или Version == 0 для имени заявки не блокирует создание.
        using var zeroVersion = new Rig();
        zeroVersion.Put("/s3/clusters/demo/config",
            """{"platform":"owns3","nodes":1,"created_unix":1}""");
        zeroVersion.Store.Versions["/s3/clusters/demo/config"] = 0;
        var allowed = await ClusterApiRoutes.CreateAsync(
            Request(), zeroVersion.Repo, NoPair, CancellationToken.None);
        allowed.StatusCode.Should().Be(201);

        using var otherOrdinary = new Rig();
        otherOrdinary.Put("/s3/clusters/other/config",
            """{"platform":"owns3","nodes":1,"created_unix":1}""");
        var ordinary = await ClusterApiRoutes.CreateAsync(
            Request(), otherOrdinary.Repo, NoPair, CancellationToken.None);
        ordinary.StatusCode.Should().Be(201);
    }

    [Fact]
    public async Task Create_HalfSpecialPair_422()
    {
        foreach (var pair in new[] { ("only-access", ""), ("", "only-secret"), ("", "") })
        {
            using var rig = new Rig();
            var response = await ClusterApiRoutes.CreateAsync(
                Request(etcdBackup: true), rig.Repo, pair, CancellationToken.None);
            response.StatusCode.Should().Be(422);
            rig.Store.Writes.Should().Be(0);
        }

        using var full = new Rig();
        var ok = await ClusterApiRoutes.CreateAsync(
            Request(etcdBackup: true), full.Repo, ("access", "secret"), CancellationToken.None);
        ok.StatusCode.Should().Be(201);

        using var ordinary = new Rig();
        var ordinaryOk = await ClusterApiRoutes.CreateAsync(
            Request(), ordinary.Repo, ("", ""), CancellationToken.None);
        ordinaryOk.StatusCode.Should().Be(201);
    }

    [Fact]
    public async Task Create_Channel3Unavailable_503()
    {
        using var rig = new Rig();
        rig.Store.Unavailable = true;

        var created = await ClusterApiRoutes.CreateAsync(
            Request(), rig.Repo, NoPair, CancellationToken.None);
        created.StatusCode.Should().Be(503);
        rig.Store.Writes.Should().Be(0);

        var deleted = await ClusterApiRoutes.DeleteAsync("demo", rig.Repo, CancellationToken.None);
        deleted.StatusCode.Should().Be(503);
    }

    [Fact]
    public async Task Delete_AlreadyToRemove_204()
    {
        using var missing = new Rig();
        var notFound = await ClusterApiRoutes.DeleteAsync("demo", missing.Repo, CancellationToken.None);
        notFound.StatusCode.Should().Be(404);
        missing.Store.Writes.Should().Be(0);

        using var already = new Rig();
        already.Put("/s3/clusters/demo/config",
            """{"platform":"owns3","nodes":1,"created_unix":7,"etcd_backup":true,"state":"TO_REMOVE"}""");
        var noOp = await ClusterApiRoutes.DeleteAsync("demo", already.Repo, CancellationToken.None);
        noOp.StatusCode.Should().Be(204);
        already.Store.Writes.Should().Be(0);

        using var active = new Rig();
        active.Put("/s3/clusters/demo/config",
            """{"platform":"owns3","nodes":2,"created_unix":7,"etcd_backup":true}""");
        var accepted = await ClusterApiRoutes.DeleteAsync("demo", active.Repo, CancellationToken.None);
        accepted.StatusCode.Should().Be(202);
        active.Store.Writes.Should().Be(1);
        var updated = DomainValidation.TryParseConfig(active.Store.Values["/s3/clusters/demo/config"]!)
            .Throw().Value;
        updated.Should().Be(new ClusterConfig("owns3", 2, 7, true, "TO_REMOVE"));

        var repeated = await ClusterApiRoutes.DeleteAsync("demo", active.Repo, CancellationToken.None);
        repeated.StatusCode.Should().Be(204);
        active.Store.Writes.Should().Be(1);
    }
}
