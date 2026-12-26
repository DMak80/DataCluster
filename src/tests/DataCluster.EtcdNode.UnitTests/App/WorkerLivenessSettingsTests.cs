using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Пороги живости воркеров (arch/etcdnode/00-etcd-contract.md §5,
// 08-operability.md §5): дефолты 30/90, env-фоллбек, bootstrap seed,
// fail-fast старта и live-применения с инвариантом 0 < activeSec < unreachableSec.
public class WorkerLivenessSettingsTests
{
    private static Dictionary<string, string?> Base() => new()
    {
        ["ETCDNODE_ROLE"] = "external",
        ["ETCDNODE_NODE_NAME"] = "etcd1",
        ["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd1:8080",
        ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
        ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
        ["ETCDNODE_DOCKER__NETWORK"] = "pgw-contour",
    };

    private static Func<string, string?> Reader(Dictionary<string, string?> env)
        => key => env.TryGetValue(key, out var value) ? value : null;

    private static SettingsDocument Doc(params (string Key, string Value)[] items)
        => SettingsDocument.From([.. items.Select(p => new Kv(p.Key, p.Value, 1))]);

    private static EtcdNodeSettingsApplier NewApplier(EtcdNodeOptions options, EtcdNodeOptionsProvider provider)
    {
        var provisioning = new EtcdProvisioningOptions(
            options.Docker.Mode, options.Docker.Network, options.Docker.Images.EtcdNode,
            "local", options.Thresholds.NodeBootSec, options.Thresholds.NodeDeadSec,
            options.Thresholds.HealthIntervalSec, EtcdNodeEnv.RenderAgentEnv(options));
        return new EtcdNodeSettingsApplier(
            provider, provisioning, NullLogger<EtcdNodeSettingsApplier>.Instance);
    }

    [Fact]
    public void Defaults_Active30Unreachable90_AndEnvOverride()
    {
        var defaults = EtcdNodeEnv.Load(Reader(Base()));
        defaults.Workers.ActiveSec.Should().Be(30);
        defaults.Workers.UnreachableSec.Should().Be(90);

        var env = Base();
        env["ETCDNODE_WORKERS__ACTIVE_SEC"] = "12";
        env["ETCDNODE_WORKERS__UNREACHABLE_SEC"] = "45";
        var overridden = EtcdNodeEnv.Load(Reader(env));
        overridden.Workers.ActiveSec.Should().Be(12);
        overridden.Workers.UnreachableSec.Should().Be(45);
    }

    [Fact]
    public void Merge_AppliesSettingsKeys_AndFallsBackOnInvalidValues()
    {
        var baseOptions = EtcdNodeEnv.Load(Reader(Base()));
        var merged = EtcdNodeEnv.Merge(Doc(
            (SettingsKeys.WorkersActiveSec, "5"),
            (SettingsKeys.WorkersUnreachableSec, "20")), baseOptions);
        merged.Workers.ActiveSec.Should().Be(5);
        merged.Workers.UnreachableSec.Should().Be(20);

        var broken = EtcdNodeEnv.Merge(Doc(
            (SettingsKeys.WorkersActiveSec, "abc"),
            (SettingsKeys.WorkersUnreachableSec, "abc")), baseOptions);
        broken.Workers.ActiveSec.Should().Be(30, "invalid int falls back to base");
        broken.Workers.UnreachableSec.Should().Be(90, "invalid int falls back to base");
    }

    [Fact]
    public void EnsureValid_AndApplier_RejectInvalidLiveness_KeepingPreviousSnapshot()
    {
        var baseOptions = EtcdNodeEnv.Load(Reader(Base()));
        foreach (var (active, unreachable) in new[] { (0, 90), (30, 30), (90, 30) })
        {
            var candidate = EtcdNodeEnv.Load(Reader(Base()));
            candidate.Workers.ActiveSec = active;
            candidate.Workers.UnreachableSec = unreachable;
            var act = () => EtcdNodeStartupChecks.EnsureValid(candidate);
            act.Should().Throw<InvalidOperationException>();
        }

        var provider = new EtcdNodeOptionsProvider(baseOptions);
        var applier = NewApplier(baseOptions, provider);
        var invalid = applier.Apply(Doc(
            (SettingsKeys.WorkersActiveSec, "0"),
            (SettingsKeys.WorkersUnreachableSec, "90")));
        invalid.Should().BeFalse();
        provider.Current.Should().BeSameAs(baseOptions, "previous snapshot is kept");
        provider.Current.Workers.ActiveSec.Should().Be(30);
        provider.Current.Workers.UnreachableSec.Should().Be(90);

        var valid = applier.Apply(Doc(
            (SettingsKeys.WorkersActiveSec, "10"),
            (SettingsKeys.WorkersUnreachableSec, "40")));
        valid.Should().BeTrue();
        provider.Current.Workers.ActiveSec.Should().Be(10);
        provider.Current.Workers.UnreachableSec.Should().Be(40);
    }

    [Fact]
    public void BuildSeedSettings_WritesBothLivenessKeys()
    {
        var options = EtcdNodeEnv.Load(Reader(Base()));

        var settings = EtcdNodeEnv.BuildSeedSettings(options);

        settings[SettingsKeys.WorkersActiveSec].Should().Be("30");
        settings[SettingsKeys.WorkersUnreachableSec].Should().Be("90");
    }
}
