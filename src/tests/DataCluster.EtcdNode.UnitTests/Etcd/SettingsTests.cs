using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Etcd;

// Контракт /settings/** (arch/etcdnode/00-etcd-contract.md §5):
// парсер снапшота, fail-fast валидация, писатель отсутствующих ключей,
// поллинг с атомарным применением и отвержением невалидных наборов.
public class SettingsDocumentTests
{
    private static IReadOnlyList<Kv> Kv(params (string Key, string Value)[] items)
        => [.. items.Select(p => new Kv(p.Key, p.Value, 1))];

    [Fact]
    public void From_KeepsOnlySettingsPrefix_IgnoresForeignAndUnknownKeys()
    {
        var doc = SettingsDocument.From(Kv(
            (SettingsKeys.ThresholdsNodeBootSec, "55"),
            (SettingsKeys.Mode, "docker"),
            ("/etcd/config", "{}"),                       // чужой домен — мимо
            (SettingsKeys.Prefix + "unknown/key", "x"))); // неизвестный ключ префикса — толерантно

        doc.GetInt(SettingsKeys.ThresholdsNodeBootSec).Should().Be(55);
        doc.GetString(SettingsKeys.Mode).Should().Be("docker");
        doc.GetString(SettingsKeys.Prefix + "unknown/key").Should().Be("x");
        doc.Values.Keys.Should().OnlyContain(k => k.StartsWith(SettingsKeys.Prefix, StringComparison.Ordinal));
    }

    [Fact]
    public void TypedGetters_MissingOrBrokenValue_BehaveAsAbsent()
    {
        var doc = SettingsDocument.From(Kv(
            (SettingsKeys.LoopsScanIntervalSec, "abc"),   // битое число
            (SettingsKeys.LoopsWatchdogEnabled, "true")));

        doc.GetInt(SettingsKeys.LoopsScanIntervalSec).Should().BeNull();
        doc.GetInt(SettingsKeys.LoopsKeepaliveSec).Should().BeNull(); // ключа нет
        doc.GetBool(SettingsKeys.LoopsWatchdogEnabled).Should().BeTrue();
    }

    [Fact]
    public void FullCanonicalKeySet_IsCoveredBySettingsKeys()
    {
        // Канон 00-etcd-contract §5: полный состав ключей контура.
        var keys = new[]
        {
            SettingsKeys.Mode,
            SettingsKeys.DockerHostName(0), SettingsKeys.DockerHostEndpoint(0),
            SettingsKeys.DockerNetwork, SettingsKeys.DockerImage,
            SettingsKeys.DockerTlsCa, SettingsKeys.DockerTlsCert, SettingsKeys.DockerTlsKey,
            SettingsKeys.DockerSshKey, SettingsKeys.DockerSshFingerprint,
            SettingsKeys.ThresholdsNodeBootSec, SettingsKeys.ThresholdsNodeDeadSec,
            SettingsKeys.ThresholdsHealthIntervalSec,
            SettingsKeys.LoopsScanIntervalSec, SettingsKeys.LoopsKeepaliveSec,
            SettingsKeys.LoopsWatchdogEnabled, SettingsKeys.LoopsWatchdogMultiplier,
            SettingsKeys.LoopsWatchdogCheckIntervalSec,
            SettingsKeys.SnapshotsIntervalMin, SettingsKeys.SnapshotsMinIntervalSec,
            SettingsKeys.SnapshotsRetryIntervalSec, SettingsKeys.SnapshotsTimeoutSec,
            SettingsKeys.SnapshotsRetentionFiles, SettingsKeys.SnapshotsRetentionObjects,
            SettingsKeys.SnapshotsMaintenanceIntervalMin,
            SettingsKeys.S3CaPem,
        };
        keys.Should().OnlyContain(k => k.StartsWith("/settings/", StringComparison.Ordinal));
        SettingsKeys.S3CaPem.Should().Be("/settings/etcdnode/s3/caPem");
    }
}

public class SettingsValidationTests
{
    [Fact]
    public void Defaults_AreValid()
    {
        SettingsValidation.Thresholds(100, 300, 15).Should().BeTrue();
        SettingsValidation.Loops(5, 5, 2, 15).Should().BeTrue();
        SettingsValidation.WatchdogGuard(5, 5, 2, 15).Should().BeTrue();
        SettingsValidation.Snapshots(60, 5, 300, 30, 3, 3, 60).Should().BeTrue();
    }

    [Theory]
    [InlineData(101, 300, 15)] // NodeBootSec выше потолка
    [InlineData(0, 300, 15)]
    [InlineData(100, 0, 15)]
    [InlineData(100, 300, 0)]
    public void Thresholds_Invalid_False(int boot, int dead, int health)
        => SettingsValidation.Thresholds(boot, dead, health).Should().BeFalse();

    [Fact]
    public void Snapshots_RetentionFiles_Below3OrAboveObjects_Invalid()
    {
        SettingsValidation.Snapshots(60, 5, 300, 30, 2, 3, 60).Should().BeFalse();
        SettingsValidation.Snapshots(60, 5, 300, 30, 4, 3, 60).Should().BeFalse();
        SettingsValidation.Snapshots(60, 5, 300, 30, 3, 0, 60).Should().BeFalse();
    }

    [Fact]
    public void WatchdogGuard_ScanNotBelowThreshold_Invalid()
        => SettingsValidation.WatchdogGuard(30, 5, 2, 15).Should().BeFalse(); // 30 >= 30
}

public class SettingsStoreTests
{
    [Fact]
    public async Task WriteMissing_WritesOnlyAbsentKeys()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "manual-value", // ручное/продовое значение
        });
        var values = new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "100",
            [SettingsKeys.ThresholdsNodeDeadSec] = "300",
        };

        var result = await SettingsStore.WriteMissingAsync(
            gateway, "http://localhost:2379", values, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Should().Be(1, "only the absent key is written");
        gateway.Store[SettingsKeys.ThresholdsNodeBootSec].Should().Be("manual-value", "existing keys are never overwritten");
        gateway.Store[SettingsKeys.ThresholdsNodeDeadSec].Should().Be("300");
    }
}

public class SettingsPollerTests
{
    private sealed class Applier
    {
        public SettingsDocument? Last;
        public bool Accept = true;
        public bool Apply(SettingsDocument doc) { Last = doc; return Accept; }
    }

    [Fact]
    public async Task PollOnce_AppliesWholePrefix_AtomicSnapshot()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "55",
            [SettingsKeys.LoopsScanIntervalSec] = "3",
        });
        var applier = new Applier();
        var poller = new SettingsPoller(gateway, "http://localhost:2379", TimeSpan.FromSeconds(5), applier.Apply);

        (await poller.PollOnceAsync(TestContext.Current.CancellationToken)).Should().BeTrue();

        applier.Last.Should().NotBeNull();
        applier.Last!.GetInt(SettingsKeys.ThresholdsNodeBootSec).Should().Be(55);
        applier.Last.GetInt(SettingsKeys.LoopsScanIntervalSec).Should().Be(3);
        poller.AppliedCount.Should().Be(1);
    }

    [Fact]
    public async Task PollOnce_RejectedSet_NotCounted()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "55",
        });
        var applier = new Applier { Accept = false };
        var poller = new SettingsPoller(gateway, "http://localhost:2379", TimeSpan.FromSeconds(5), applier.Apply);

        (await poller.PollOnceAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
        poller.AppliedCount.Should().Be(0);
    }

    [Fact]
    public async Task PollOnce_EmptyPrefix_AppliesEmptySnapshot_EnvFallback()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>());
        var applier = new Applier();
        var poller = new SettingsPoller(gateway, "http://localhost:2379", TimeSpan.FromSeconds(5), applier.Apply);

        // Пустой префикс (внешний контур без ключей) — применён как есть:
        // фоллбек на env решает вызывающий (Merge), снапшот атомарен.
        (await poller.PollOnceAsync(TestContext.Current.CancellationToken)).Should().BeTrue();
        applier.Last!.Values.Should().BeEmpty();
    }
}
