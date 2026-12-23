using System.Text.Json;
using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Api.Operations;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.App;

// Эффективный конфиг (arch/etcdnode/07-api.md §1 GET /api/etcd/config): состав групп ровно по
// канону, значения — из EtcdNodeOptions; секретные секции (Etcd-endpoints,
// Api/TLS, Docker Tls/Ssh, S3 CA-бандл/Hosts) в тело НЕ попадают.
public class EtcdNodeEffectiveConfigTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Не-дефолтные значения: перепутанные поля ловятся сравнением.
    private static EtcdNodeOptions Sample() => new()
    {
        Role = EtcdNodeRole.External,
        NodeName = "etcd1",
        Api = new ApiOptions { AdvertiseUrl = "https://secret-api:8080" },
        Thresholds = new ThresholdsOptions { NodeBootSec = 55, NodeDeadSec = 666, HealthIntervalSec = 7 },
        Loops = new LoopsOptions
        {
            ScanIntervalSec = 3,
            KeepaliveSec = 4,
            Watchdog = new DataCluster.Shared.Core.Hosting.WatchdogOptions
                { Enabled = true, Multiplier = 5, CheckIntervalSec = 6 },
        },
        Snapshots = new SnapshotOptions
        {
            IntervalMin = 11,
            MinIntervalSec = 22,
            MaintenanceIntervalMin = 33,
            RetentionFiles = 44,
            RetentionObjects = 55,
            RetryIntervalSec = 66,
            TimeoutSec = 77,
        },
        Docker = new DockerOptions
        {
            Mode = "Plain",
            Network = "pgw-contour-test",
            Images = new DockerImagesOptions { EtcdNode = "etcd-img" },
            Hosts = [new DockerHostOptions { Name = "local", Endpoint = "unix:///var/run/docker.sock" }],
        },
    };

    [Fact]
    public void From_CanonicalOptions_MapsAllGroups()
    {
        // Arrange
        var o = Sample();

        // Act
        using var doc = JsonDocument.Parse(
            JsonSerializer.Serialize(EtcdNodeEffectiveConfig.From(o), Json));

        // Assert — каждое поле равно значению Options (не-дефолты ловят путаницу полей)
        var root = doc.RootElement;
        root.GetProperty("source").GetString().Should().Be("env-fallback", "no /settings/** keys — env fallback (arch/etcdnode/07-api.md §2)");

        var thresholds = root.GetProperty("thresholds");
        thresholds.GetProperty("nodeBootSec").GetInt32().Should().Be(55);
        thresholds.GetProperty("nodeDeadSec").GetInt32().Should().Be(666);
        thresholds.GetProperty("healthIntervalSec").GetInt32().Should().Be(7);

        var loops = root.GetProperty("loops");
        loops.GetProperty("scanIntervalSec").GetInt32().Should().Be(3);
        loops.GetProperty("keepaliveSec").GetInt32().Should().Be(4);
        var watchdog = loops.GetProperty("watchdog");
        watchdog.GetProperty("enabled").GetBoolean().Should().Be(true);
        watchdog.GetProperty("multiplier").GetInt32().Should().Be(5);
        watchdog.GetProperty("checkIntervalSec").GetInt32().Should().Be(6);

        var nodeSnapshot = root.GetProperty("nodeSnapshot");
        nodeSnapshot.GetProperty("intervalMin").GetInt32().Should().Be(11);
        nodeSnapshot.GetProperty("minIntervalSec").GetInt32().Should().Be(22);
        nodeSnapshot.GetProperty("maintenanceIntervalMin").GetInt32().Should().Be(33);
        nodeSnapshot.GetProperty("retentionFiles").GetInt32().Should().Be(44);
        nodeSnapshot.GetProperty("retentionObjects").GetInt32().Should().Be(55);
        nodeSnapshot.GetProperty("retryIntervalSec").GetInt32().Should().Be(66);
        nodeSnapshot.GetProperty("timeoutSec").GetInt32().Should().Be(77);

        var docker = root.GetProperty("docker");
        docker.GetProperty("mode").GetString().Should().Be("Plain");
        docker.GetProperty("network").GetString().Should().Be("pgw-contour-test");
        docker.GetProperty("images").GetProperty("etcdNode").GetString().Should().Be("etcd-img");
        docker.EnumerateObject().Select(p => p.Name).Should().Equal("mode", "network", "images");
    }

    [Fact]
    public void From_EtcdSourcedOptions_ReportsEtcdSource()
    {
        // Arrange
        var o = Sample();
        o.ConfigSource = "etcd";

        // Act
        using var doc = JsonDocument.Parse(
            JsonSerializer.Serialize(EtcdNodeEffectiveConfig.From(o), Json));

        // Assert
        doc.RootElement.GetProperty("source").GetString().Should().Be("etcd");
    }

    [Fact]
    public void From_SerializedBody_HasNoSecretKeys()
    {
        // Arrange
        var o = Sample();

        // Act
        using var doc = JsonDocument.Parse(
            JsonSerializer.Serialize(EtcdNodeEffectiveConfig.From(o), Json));

        // Assert — ровно 5 ключей верхнего уровня канона (arch/etcdnode/07-api.md §1):
        // любой ЛИШНИЙ ( unmapped-поле Options, добавленное «для диагностики»)
        // валит тест — секретные секции наружу не выходят по whitelist, а здесь
        // лочится сам состав тела.
        var topKeys = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToList();
        topKeys.Should().Equal("docker", "loops", "nodeSnapshot", "source", "thresholds");

        // Секретные секции не выходят и по JSON-тексту (защита в глубину).
        var text = doc.RootElement.GetRawText();
        text.Should().NotContain("\"tls\"");
        text.Should().NotContain("\"ssh\"");
        text.Should().NotContain("\"endpoints\"");
        text.Should().NotContain("\"dir\"");
        text.Should().NotContain("\"hosts\"");
        text.Should().NotContain("secret");
    }
}
