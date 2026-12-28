using System.Text;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class DomainValidationTests
{
    private static readonly (string AccessKey, string SecretKey) FullPair = ("backup-access", "backup-secret");

    private static CreateInstanceRequest Instance(
        string name = "east1",
        string? placement = """{"docker_host":"h1"}""",
        string? resources = """{"cpu":"2","mem":"4Gi","disk":"200Gi"}""")
        => new(name, placement is null ? null : DomainJson.TryParse<PlacementSelector>(placement).Throw().Value,
            resources is null ? null : DomainJson.TryParse<NodeResources>(resources).Throw().Value);

    private static CreateClusterRequest Request(
        string name = "demo",
        string platform = "owns3",
        IReadOnlyList<CreateInstanceRequest>? instances = null,
        bool? etcdBackup = null)
        => new(name, platform, instances ?? [Instance()], etcdBackup);

    private static Dictionary<string, SettingsReadItem> Configs(params (string Key, string Json, ulong Version)[] items)
        => items.ToDictionary(
            item => item.Key,
            item => new SettingsReadItem(
                item.Key, Convert.ToBase64String(Encoding.UTF8.GetBytes(item.Json)), 1, item.Version),
            StringComparer.Ordinal);

    [Fact]
    public void Name_PatternAndLength()
    {
        foreach (var valid in new[] { "a", "demo_1", new string('a', 63) })
        {
            var result = DomainValidation.ValidateCreate(
                Request(name: valid), Configs(), FullPair, out var status);
            result.IsSuccess.Should().BeTrue($"имя «{valid[..Math.Min(8, valid.Length)]}» допустимо");
            status.Should().Be(200);
        }

        string[] invalid =
        [
            "", "A", "1abc", "a-b", "a.b", new string('a', 64), "демо", "_demo", "demo\n",
        ];
        foreach (var bad in invalid)
        {
            var result = DomainValidation.ValidateCreate(
                Request(name: bad), Configs(), FullPair, out var status);
            result.IsSuccess.Should().BeFalse($"имя «{bad}» недопустимо");
            status.Should().Be(400);
        }
    }

    [Fact]
    public void Platform_MustBeOwns3()
    {
        DomainValidation.ValidateCreate(Request(platform: "owns3"), Configs(), FullPair, out var ok)
            .IsSuccess.Should().BeTrue();
        ok.Should().Be(200);

        foreach (var bad in new[] { "", "ownS3", "minio", "OWN3" })
        {
            DomainValidation.ValidateCreate(Request(platform: bad), Configs(), FullPair, out var status)
                .IsSuccess.Should().BeFalse();
            status.Should().Be(400);
        }
    }

    [Fact]
    public void Instances_0To9AndUnique()
    {
        foreach (var count in new[] { 0, 1, 9 })
        {
            var instances = Enumerable.Range(0, count)
                .Select(i => Instance($"i{i}")).ToArray();
            DomainValidation.ValidateCreate(Request(instances: instances), Configs(), FullPair, out var status)
                .IsSuccess.Should().BeTrue($"количество инстансов {count} допустимо");
            status.Should().Be(200);
        }

        var ten = Enumerable.Range(0, 10).Select(i => Instance($"i{i}")).ToArray();
        DomainValidation.ValidateCreate(Request(instances: ten), Configs(), FullPair, out var tooMany)
            .IsSuccess.Should().BeFalse();
        tooMany.Should().Be(400);

        DomainValidation.ValidateCreate(Request(instances: [Instance("east1"), Instance("east1")]),
            Configs(), FullPair, out var duplicate).IsSuccess.Should().BeFalse();
        duplicate.Should().Be(400);

        DomainValidation.ValidateCreate(Request(instances: [Instance("Bad-Name")]),
            Configs(), FullPair, out var badName).IsSuccess.Should().BeFalse();
        badName.Should().Be(400);
    }

    [Fact]
    public void Placement_NotEmpty()
    {
        DomainValidation.ValidateCreate(Request(), Configs(), FullPair, out var ok)
            .IsSuccess.Should().BeTrue();
        ok.Should().Be(200);

        string[] invalid =
        [
            "{}",
            """{"docker_host":""}""",
            """{"docker_host":"   "}""",
            """{"future_key":"x"}""",
            """{"docker_host":null}""",
        ];
        foreach (var json in invalid)
        {
            var selector = DomainJson.TryParse<PlacementSelector>(json).Throw().Value;
            DomainValidation.IsValidPlacement(selector).Should().BeFalse(json);
            DomainValidation.ValidateCreate(Request(instances: [Instance(placement: json)]),
                Configs(), FullPair, out var status).IsSuccess.Should().BeFalse(json);
            status.Should().Be(400);
        }

        DomainValidation.ValidateCreate(
            Request(instances: [Instance(placement: """{"docker_host":"h1","swarm_labels":{"geo":"dc1"}}""")]),
            Configs(), FullPair, out var conjunction).IsSuccess.Should().BeTrue();
        conjunction.Should().Be(200);
    }

    [Fact]
    public void Resources_CpuMemDiskBounds()
    {
        string[] valid =
        [
            """{"cpu":"0.01","mem":"1Gi","disk":"1Gi"}""",
            """{"cpu":"2","mem":"4Gi","disk":"200Gi"}""",
            """{"cpu":"64","mem":"65536Gi","disk":"65536Gi"}""",
        ];
        foreach (var json in valid)
        {
            DomainValidation.ValidateCreate(Request(instances: [Instance(resources: json)]),
                Configs(), FullPair, out var status).IsSuccess.Should().BeTrue(json);
            status.Should().Be(200);
        }

        string[] invalid =
        [
            """{"cpu":"0.001","mem":"4Gi","disk":"200Gi"}""",
            """{"cpu":"64.01","mem":"4Gi","disk":"200Gi"}""",
            """{"cpu":"-1","mem":"4Gi","disk":"200Gi"}""",
            """{"cpu":"abc","mem":"4Gi","disk":"200Gi"}""",
            """{"cpu":"2","mem":"0Gi","disk":"200Gi"}""",
            """{"cpu":"2","mem":"65537Gi","disk":"200Gi"}""",
            """{"cpu":"2","mem":"4G","disk":"200Gi"}""",
            """{"cpu":"2","mem":"4Gi","disk":"0Gi"}""",
            """{"cpu":"2","mem":"4Gi","disk":"65537Gi"}""",
            """{"cpu":"2","mem":"4.5Gi","disk":"200Gi"}""",
        ];
        foreach (var json in invalid)
        {
            var resources = DomainJson.TryParse<NodeResources>(json).Throw().Value;
            DomainValidation.IsValidResources(resources).Should().BeFalse(json);
            DomainValidation.ValidateCreate(Request(instances: [Instance(resources: json)]),
                Configs(), FullPair, out var status).IsSuccess.Should().BeFalse(json);
            status.Should().Be(400);
        }
    }

    [Fact]
    public void EtcdBackup_Uniqueness409()
    {
        var otherBackup = Configs(
            ("/s3/clusters/other/config",
                """{"platform":"owns3","nodes":1,"created_unix":1,"etcd_backup":true}""", 1));
        DomainValidation.ValidateCreate(Request(etcdBackup: true), otherBackup, FullPair, out var collision)
            .IsSuccess.Should().BeFalse();
        collision.Should().Be(409);

        var sameName = Configs(
            ("/s3/clusters/demo/config",
                """{"platform":"owns3","nodes":1,"created_unix":1}""", 1));
        DomainValidation.ValidateCreate(Request(), sameName, FullPair, out var concurrent)
            .IsSuccess.Should().BeFalse();
        concurrent.Should().Be(409);

        var zeroVersion = Configs(
            ("/s3/clusters/demo/config",
                """{"platform":"owns3","nodes":1,"created_unix":1}""", 0));
        DomainValidation.ValidateCreate(Request(), zeroVersion, FullPair, out var absent)
            .IsSuccess.Should().BeTrue();
        absent.Should().Be(200);

        // Нечитаемый config с Version > 0 занимает имя и не позволяет подтвердить
        // единственность etcd_backup=true (arch/s3worker/07-api.md §1/§3).
        var brokenOwn = Configs(("/s3/clusters/demo/config", "{not-json", 1));
        DomainValidation.ValidateCreate(Request(), brokenOwn, FullPair, out var brokenName)
            .IsSuccess.Should().BeFalse();
        brokenName.Should().Be(409);
        DomainValidation.ValidateCreate(Request(etcdBackup: true), brokenOwn, FullPair, out var brokenBackupName)
            .IsSuccess.Should().BeFalse();
        brokenBackupName.Should().Be(409);

        var brokenOther = Configs(("/s3/clusters/other/config", "{not-json", 1));
        DomainValidation.ValidateCreate(Request(etcdBackup: true), brokenOther, FullPair, out var brokenBackupOther)
            .IsSuccess.Should().BeFalse();
        brokenBackupOther.Should().Be(409);
        DomainValidation.ValidateCreate(Request(), brokenOther, FullPair, out var ordinaryAfterBroken)
            .IsSuccess.Should().BeTrue();
        ordinaryAfterBroken.Should().Be(200);

        DomainValidation.ValidateCreate(Request(etcdBackup: true), Configs(), FullPair, out var first)
            .IsSuccess.Should().BeTrue();
        first.Should().Be(200);
    }

    [Fact]
    public void EtcdBackup_HalfPair422()
    {
        (string AccessKey, string SecretKey)[] badPairs =
        [
            ("only-access", ""),
            ("", "only-secret"),
            ("", ""),
        ];
        foreach (var pair in badPairs)
        {
            DomainValidation.ValidateCreate(Request(etcdBackup: true), Configs(), pair, out var status)
                .IsSuccess.Should().BeFalse();
            status.Should().Be(422);
        }

        DomainValidation.ValidateCreate(Request(etcdBackup: true), Configs(), FullPair, out var ok)
            .IsSuccess.Should().BeTrue();
        ok.Should().Be(200);

        DomainValidation.ValidateCreate(Request(), Configs(), ("", ""), out var normal)
            .IsSuccess.Should().BeTrue();
        normal.Should().Be(200);
    }

    [Fact]
    public void Config_WithoutStateIsActive()
    {
        var active = DomainValidation.TryParseConfig(
            """{"platform":"owns3","nodes":3,"created_unix":1760156800}""").Throw().Value;
        active.Platform.Should().Be("owns3");
        active.Nodes.Should().Be(3);
        active.CreatedUnix.Should().Be(1760156800);
        active.EtcdBackup.Should().BeNull();
        active.State.Should().BeNull();
        active.IsActive.Should().BeTrue();
        DomainValidation.IsActive(active).Should().BeTrue();

        var notInitialized = DomainValidation.TryParseConfig(
            """{"platform":"owns3","nodes":3,"created_unix":1760156800,"state":"NOT_INITIALIZED"}""")
            .Throw().Value;
        notInitialized.State.Should().Be("NOT_INITIALIZED");
        notInitialized.IsActive.Should().BeFalse();

        var toRemove = DomainValidation.TryParseConfig(
            """{"platform":"owns3","nodes":0,"created_unix":1760156800,"etcd_backup":true,"state":"TO_REMOVE"}""")
            .Throw().Value;
        toRemove.EtcdBackup.Should().BeTrue();
        toRemove.IsActive.Should().BeFalse();
        DomainValidation.IsActive(null).Should().BeFalse();
    }

    [Fact]
    public void UnknownKeysAndFields_AreTolerated()
    {
        var config = DomainValidation.TryParseConfig(
            """{"platform":"owns3","nodes":2,"created_unix":1760156800,"future_field":{"x":1}}""")
            .Throw().Value;
        config.Nodes.Should().Be(2);

        var placement = DomainValidation.TryParsePlacement(
            """{"docker_host":"h1","future_attr":"ignored"}""").Throw().Value;
        placement.DockerHost.Should().Be("h1");

        var resources = DomainValidation.TryParseResources(
            """{"cpu":"2","mem":"4Gi","disk":"200Gi","future":"x"}""").Throw().Value;
        resources.Cpu.Should().Be("2");

        var secrets = DomainValidation.TryParseSecrets(
            """{"root_user":"root","root_password":"pw","access_keys":[],"future":true}""")
            .Throw().Value;
        secrets.RootUser.Should().Be("root");

        var existing = Configs(
            ("/s3/clusters/other/config",
                """{"platform":"owns3","nodes":1,"created_unix":1,"future":1}""", 1),
            ("/s3/clusters/other/links", """[{"a":"i1","b":"i2"}]""", 1),
            ("/s3worker/portalloc/other", """{}""", 1));
        DomainValidation.ValidateCreate(Request(), existing, FullPair, out var status)
            .IsSuccess.Should().BeTrue();
        status.Should().Be(200);
    }

    [Fact]
    public void BrokenJson_DoesNotThrow()
    {
        DomainValidation.TryParseConfig("{not-json").IsSuccess.Should().BeFalse();
        DomainValidation.TryParsePlacement("{not-json").IsSuccess.Should().BeFalse();
        DomainValidation.TryParseResources("{not-json").IsSuccess.Should().BeFalse();
        DomainValidation.TryParseSecrets("{not-json").IsSuccess.Should().BeFalse();
        DomainValidation.TryParseUsage("{not-json").IsSuccess.Should().BeFalse();
        DomainValidation.TryParsePortAlloc("{not-json").IsSuccess.Should().BeFalse();
        DomainValidation.TryParseWorkJournal("{not-json").IsSuccess.Should().BeFalse();
        // Скалярные ключи — plain-строки, поэтому "{not-json" валиден как plain;
        // невалидно только пустое значение.
        DomainValidation.TryParseString("").IsSuccess.Should().BeFalse();

        var existing = Configs(
            ("/s3/clusters/broken/config", "{not-json", 1),
            ("/s3/clusters/other/config",
                """{"platform":"owns3","nodes":1,"created_unix":1}""", 1));
        var result = DomainValidation.ValidateCreate(Request(), existing, FullPair, out var status);
        result.IsSuccess.Should().BeTrue();
        status.Should().Be(200);
    }
}
