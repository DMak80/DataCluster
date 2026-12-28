using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Конфигурация из etcd (arch/etcdnode/01-agent.md §3): Load-from-etcd с
// env-фоллбеком, live-применение поллером, невалидный набор отвергается.
public class SettingsFromEtcdTests
{
    private const string Endpoint = "http://localhost:2379";

    private static Dictionary<string, string?> Env()
        => new()
        {
            ["ETCDNODE_ROLE"] = "external",
            ["ETCDNODE_NODE_NAME"] = "etcd1",
            ["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd1:8080",
            ["ETCDNODE_DOCKER__MODE"] = "Plain",
            ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
            ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
            ["ETCDNODE_DOCKER__NETWORK"] = "env-contour",
            ["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "60",
        };

    private static SettingsDocument Doc(params (string Key, string Value)[] items)
        => SettingsDocument.From([.. items.Select(p => new DataCluster.Shared.Etcd.Client.Kv(p.Key, p.Value, 1))]);

    [Fact]
    public void Merge_EtcdValuesOverride_MissingFallBackToEnv()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var doc = Doc(
            (SettingsKeys.ThresholdsNodeBootSec, "40"),      // из etcd
            (SettingsKeys.DockerNetwork, "etcd-contour"),    // из etcd
            (SettingsKeys.LoopsScanIntervalSec, "7"));       // из etcd

        var merged = EtcdNodeEnv.Merge(doc, envOptions);

        merged.ConfigSource.Should().Be("etcd");
        merged.Thresholds.NodeBootSec.Should().Be(40);
        merged.Docker.Network.Should().Be("etcd-contour");
        merged.Loops.ScanIntervalSec.Should().Be(7);
        merged.Thresholds.NodeDeadSec.Should().Be(300, "missing key falls back to env/default");
        merged.Docker.Hosts.Should().ContainSingle().Which.Name.Should().Be("local", "missing docker keys fall back to env");
        merged.Api.AdvertiseUrl.Should().Be("https://etcd1:8080");
    }

    [Fact]
    public void Merge_EmptySnapshot_EnvFallbackSource()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var merged = EtcdNodeEnv.Merge(SettingsDocument.Empty, envOptions);
        merged.ConfigSource.Should().Be("env-fallback");
        merged.Thresholds.NodeBootSec.Should().Be(60);
    }

    [Fact]
    public void Merge_S3CaPemOnlyWhenKeyPresent()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        envOptions.S3CaPem.Should().BeNull();
        var withCa = EtcdNodeEnv.Merge(Doc((SettingsKeys.S3CaPem, "S3-CA")), envOptions);
        withCa.S3CaPem.Should().Be("S3-CA");
        var withoutCa = EtcdNodeEnv.Merge(SettingsDocument.Empty, envOptions);
        withoutCa.S3CaPem.Should().BeNull("absent optional key = CA not set (no default)");
    }

    [Fact]
    public async Task LoadAsync_ManagedReadsEtcd_SeedUsesEnvOnly()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "33",
            [SettingsKeys.DockerNetwork] = "etcd-contour",
            [SettingsKeys.DockerHostName(0)] = "local",
            [SettingsKeys.DockerHostEndpoint(0)] = "unix:///var/run/docker.sock",
        });

        // Env агента managed-узла — только ETCDNODE_ROLE; ETCD_ARGS — флаги
        // etcd-процесса (добавляет EtcdNodeSpecBuilder); топология и
        // конфигурация агента приходят из /settings/**.
        var managedEnv = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };
        var managed = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => managedEnv.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);
        managed.ConfigSource.Should().Be("etcd");
        managed.Thresholds.NodeBootSec.Should().Be(33);
        managed.Docker.Network.Should().Be("etcd-contour");

        var seedEnv = Env();
        seedEnv["ETCDNODE_ROLE"] = "seed";
        var seed = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => seedEnv.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);
        seed.ConfigSource.Should().Be("env-fallback", "seed is configured from env only");
        seed.Thresholds.NodeBootSec.Should().Be(60);
        seed.Docker.Network.Should().Be("env-contour");
    }

    [Fact]
    public async Task LoadAsync_ManagedMinimalEnv_MergesEtcdBeforeValidation()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.DockerHostName(0)] = "local",
            [SettingsKeys.DockerHostEndpoint(0)] = "unix:///var/run/docker.sock",
            [SettingsKeys.DockerNetwork] = "etcd-contour",
        });
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };

        var loaded = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        loaded.Role.Should().Be(EtcdNodeRole.Managed);
        loaded.ConfigSource.Should().Be("etcd");
        loaded.Docker.Network.Should().Be("etcd-contour");
        loaded.Docker.Hosts.Should().ContainSingle()
            .Which.Endpoint.Should().Be("unix:///var/run/docker.sock");
        gateway.RangeCalls.Should().Be(1, "managed reads /settings/** exactly once before validation");
    }

    [Fact]
    public async Task LoadAsync_ManagedMinimalEnv_InvalidMergedSettingsFailsAfterRange()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.DockerHostName(0)] = "local",
            [SettingsKeys.DockerHostEndpoint(0)] = "unix:///var/run/docker.sock",
            [SettingsKeys.DockerNetwork] = "etcd-contour",
            [SettingsKeys.ThresholdsNodeBootSec] = "0",
        });
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid thresholds",
            "validation runs on the merged set after /settings/** is read");
        gateway.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task LoadAsync_ManagedMinimalEnv_InvalidWatchdogFailsAfterRange()
    {
        // Валидная топология из /settings/**, но невалидный watchdog:
        // scan(30) >= multiplier(2) × check(15). Managed-путь обязан упасть
        // fail-fast независимо от того, включён watchdog или нет.
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.DockerHostName(0)] = "local",
            [SettingsKeys.DockerHostEndpoint(0)] = "unix:///var/run/docker.sock",
            [SettingsKeys.DockerNetwork] = "etcd-contour",
            [SettingsKeys.LoopsScanIntervalSec] = "30",
            [SettingsKeys.LoopsWatchdogMultiplier] = "2",
            [SettingsKeys.LoopsWatchdogCheckIntervalSec] = "15",
        });
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid watchdog",
            "watchdog guard is part of the managed effective set");
        gateway.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task LoadAsync_SeedUsesEnvOnly_NoRange()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.DockerNetwork] = "etcd-contour",
        });
        var seedEnv = Env();
        seedEnv["ETCDNODE_ROLE"] = "seed";

        var seed = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => seedEnv.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        seed.ConfigSource.Should().Be("env-fallback", "seed is configured from env only");
        seed.Docker.Network.Should().Be("env-contour");
        gateway.RangeCalls.Should().Be(0, "seed never reads /settings/**");
    }

    // Вариант A (канон 01-agent.md §4): managed/external стартуют при
    // ВКЛЮЧЁННОМ auth etcd без кредов — чтение /settings/** без токена получает
    // auth-ошибку; LoadAsync НЕ падает, а возвращает env-фоллбек для поднятия
    // API. Конфигурация /settings/** перечитывается после auth (reload).
    private static EtcdHttpException AuthError()
        => new(Endpoint, 401, "{\"error\":\"etcdserver: user name is empty\",\"code\":16}");

    // Фактический ответ etcd v3.5.21 на клиентский KV-RPC learner'а (managed-член
    // до promote — learner, arch/etcdnode/05-membership.md §2).
    private static EtcdHttpException LearnerError()
        => new(Endpoint, 503, "{\"error\":\"etcdserver: rpc not supported for learner\",\"code\":14}");

    [Fact]
    public async Task LoadAsync_Managed_AuthErrorWithoutCreds_ReturnsEnvFallback()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = AuthError(),
        };
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };

        var loaded = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        loaded.Role.Should().Be(EtcdNodeRole.Managed);
        loaded.ConfigSource.Should().Be("env-fallback", "auth-enabled etcd without creds → env fallback for API startup");
        loaded.NodeName.Should().NotBeNullOrWhiteSpace("identity comes from the container hostname");
        loaded.Thresholds.NodeBootSec.Should().Be(100, "env/default fallback values are used until the authenticated reload");
        loaded.Api.AdvertiseUrl.Should().StartWith("https://");
        gateway.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task LoadAsync_External_AuthErrorWithoutCreds_ReturnsEnvFallback()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = AuthError(),
        };
        var env = Env();

        var loaded = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        loaded.Role.Should().Be(EtcdNodeRole.External);
        loaded.ConfigSource.Should().Be("env-fallback");
        loaded.Thresholds.NodeBootSec.Should().Be(60);
        loaded.Docker.Network.Should().Be("env-contour");
        loaded.Docker.Hosts.Should().ContainSingle().Which.Name.Should().Be("local");
        gateway.RangeCalls.Should().Be(1);
    }

    // Managed-член до promote — learner: range /settings/** без кредов получает
    // 503 «rpc not supported for learner» (не auth-ошибка) → тот же env-фоллбек,
    // API поднимается на env-серте (05-membership.md §2, 01-agent.md §4).
    [Theory]
    [InlineData("managed")]
    [InlineData("external")]
    public async Task LoadAsync_Learner503WithoutCreds_ReturnsEnvFallback(string role)
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = LearnerError(),
        };
        var env = role == "managed"
            ? new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" }
            : Env();

        var loaded = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        loaded.Role.Should().Be(role == "managed" ? EtcdNodeRole.Managed : EtcdNodeRole.External);
        loaded.ConfigSource.Should().Be("env-fallback", "learner 503 до promote → env fallback for API startup");
        loaded.NodeName.Should().NotBeNullOrWhiteSpace();
        loaded.Thresholds.NodeBootSec.Should().Be(role == "managed" ? 100 : 60);
        loaded.Api.AdvertiseUrl.Should().StartWith("https://");
        gateway.RangeCalls.Should().Be(1);
    }

    // Ревью N3: managed env-фоллбек при auth-ошибке/learner-503 валидирует
    // применимые к env инварианты (имя, advertise-URL, пороги, циклы,
    // watchdog-гард, слепки) до возврата options — настоящие ошибки env
    // fail-fast до старта; пропускается только DockerTopology (из /settings/**).
    [Theory]
    [InlineData("auth")]
    [InlineData("learner")]
    public async Task LoadAsync_Managed_AuthOrLearnerError_InvalidEnvThreshold_FailsFastBeforeReturn(string errorKind)
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = errorKind == "auth" ? AuthError() : LearnerError(),
        };
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };
        env["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "0";

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid thresholds",
            "managed env fallback validates env invariants fail-fast before startup");
        gateway.RangeCalls.Should().Be(1);
    }

    [Theory]
    [InlineData("auth")]
    [InlineData("learner")]
    public async Task LoadAsync_Managed_AuthOrLearnerError_InvalidEnvLoop_FailsFastBeforeReturn(string errorKind)
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = errorKind == "auth" ? AuthError() : LearnerError(),
        };
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };
        env["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = "0";

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid loops",
            "managed env fallback validates env invariants fail-fast before startup");
        gateway.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task LoadAsync_Managed_AuthError_InvalidEnvWatchdog_FailsFastBeforeReturn()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = AuthError(),
        };
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };
        // scan(30) >= multiplier(2) × check(15): watchdog-гард не выполнен.
        env["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = "30";

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid watchdog",
            "watchdog guard is part of the managed env fallback invariants");
        gateway.RangeCalls.Should().Be(1);
    }

    // Толерантность — только к фактическому ответу learner (503 + текст). Иной
    // 503 или тот же текст с другим кодом — по-прежнему fail-fast.
    [Theory]
    [InlineData(503, "{\"error\":\"etcdserver: request timed out\",\"code\":14}")]
    [InlineData(500, "{\"error\":\"etcdserver: rpc not supported for learner\",\"code\":14}")]
    public async Task LoadAsync_NonLearner503_StillFailsFast(int statusCode, string body)
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = new EtcdHttpException(Endpoint, statusCode, body),
        };
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*etcd settings range failed*");
    }

    [Fact]
    public async Task LoadAsync_External_InvalidEnvWithLearner503_StillFailsFastBeforeRange()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = LearnerError(),
        };
        var env = Env();
        env["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "0";

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid thresholds",
            "genuine env configuration errors stay fail-fast");
        gateway.RangeCalls.Should().Be(0, "env validation runs before any etcd read");
    }

    [Fact]
    public async Task LoadAsync_Seed_Learner503Gateway_StillEnvOnlyNoRange()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = LearnerError(),
        };
        var seedEnv = Env();
        seedEnv["ETCDNODE_ROLE"] = "seed";

        var seed = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => seedEnv.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        seed.ConfigSource.Should().Be("env-fallback");
        gateway.RangeCalls.Should().Be(0, "seed path is unchanged: env only, no etcd read");
    }

    [Fact]
    public async Task LoadAsync_External_InvalidEnv_StillFailsFastBeforeRange()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = AuthError(),
        };
        var env = Env();
        env["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "0";

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("invalid thresholds",
            "genuine env configuration errors stay fail-fast");
        gateway.RangeCalls.Should().Be(0, "env validation runs before any etcd read");
    }

    [Theory]
    [InlineData("managed")]
    [InlineData("external")]
    public async Task LoadAsync_NonAuthRangeError_StillFailsFast(string role)
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = new EtcdUnreachableException("etcd unreachable"),
        };
        var env = role == "managed"
            ? new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" }
            : Env();

        var act = async () => await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("etcd settings range failed");
        gateway.RangeCalls.Should().Be(1);
    }

    [Fact]
    public async Task LoadAsync_Managed_AuthErrorThenAuthenticatedReload_ReadsEtcdConfig()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "33",
            [SettingsKeys.DockerNetwork] = "etcd-contour",
            [SettingsKeys.DockerHostName(0)] = "local",
            [SettingsKeys.DockerHostEndpoint(0)] = "unix:///var/run/docker.sock",
        })
        {
            RangeError = AuthError(),
        };
        var env = new Dictionary<string, string?> { ["ETCDNODE_ROLE"] = "managed" };

        // Старт без кредов: auth-ошибка → env-фоллбек (API поднимается).
        var initial = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);
        initial.ConfigSource.Should().Be("env-fallback");
        initial.Docker.Network.Should().BeEmpty();

        // После auth: gateway с полученными кредами читает /settings/** — reload.
        gateway.RangeError = null;
        var reloaded = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);
        reloaded.ConfigSource.Should().Be("etcd");
        reloaded.Thresholds.NodeBootSec.Should().Be(33);
        reloaded.Docker.Network.Should().Be("etcd-contour");
        reloaded.Docker.Hosts.Should().ContainSingle()
            .Which.Endpoint.Should().Be("unix:///var/run/docker.sock");
        gateway.RangeCalls.Should().Be(2);
    }

    [Fact]
    public async Task LoadAsync_External_AuthErrorThenAuthenticatedReload_MergesEtcdConfig()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>
        {
            [SettingsKeys.ThresholdsNodeBootSec] = "40",
            [SettingsKeys.DockerNetwork] = "etcd-contour",
        })
        {
            RangeError = AuthError(),
        };
        var env = Env();

        var initial = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);
        initial.ConfigSource.Should().Be("env-fallback");
        initial.Docker.Network.Should().Be("env-contour");

        gateway.RangeError = null;
        var reloaded = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => env.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);
        reloaded.ConfigSource.Should().Be("etcd");
        reloaded.Thresholds.NodeBootSec.Should().Be(40);
        reloaded.Docker.Network.Should().Be("etcd-contour");
        reloaded.Docker.Hosts.Should().ContainSingle().Which.Name.Should().Be("local");
        gateway.RangeCalls.Should().Be(2);
    }

    [Fact]
    public async Task LoadAsync_Seed_AuthErrorGateway_StillEnvOnlyNoRange()
    {
        var gateway = new FakeEtcdGateway(new Dictionary<string, string>())
        {
            RangeError = AuthError(),
        };
        var seedEnv = Env();
        seedEnv["ETCDNODE_ROLE"] = "seed";

        var seed = await EtcdNodeEnv.LoadAsync(
            gateway, Endpoint, k => seedEnv.TryGetValue(k, out var v) ? v : null,
            ct: TestContext.Current.CancellationToken);

        seed.ConfigSource.Should().Be("env-fallback");
        seed.Thresholds.NodeBootSec.Should().Be(60);
        gateway.RangeCalls.Should().Be(0, "seed path is unchanged: env only, no etcd read");
    }

    [Fact]
    public void ApplyReloaded_UpdatesProviderProvisioningAndS3Ca()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var provisioning = new EtcdProvisioningOptions(
            envOptions.Docker.Mode, envOptions.Docker.Network, envOptions.Docker.Images.EtcdNode,
            "local", envOptions.Thresholds.NodeBootSec, envOptions.Thresholds.NodeDeadSec,
            envOptions.Thresholds.HealthIntervalSec, EtcdNodeEnv.RenderAgentEnv(envOptions));
        var applier = new EtcdNodeSettingsApplier(
            provider, provisioning, NullLogger<EtcdNodeSettingsApplier>.Instance);
        var validPem = SelfSignedCaPem();
        var reloaded = EtcdNodeEnv.Merge(Doc(
            (SettingsKeys.ThresholdsNodeBootSec, "45"),
            (SettingsKeys.DockerNetwork, "etcd-contour"),
            (SettingsKeys.DockerImage, "datacluster/etcdnode:test"),
            (SettingsKeys.DockerHostName(0), "local"),
            (SettingsKeys.DockerHostEndpoint(0), "unix:///var/run/docker.sock"),
            (SettingsKeys.S3CaPem, validPem)), envOptions);

        applier.ApplyReloaded(reloaded);

        provider.Current.Should().BeSameAs(reloaded, "the reloaded snapshot becomes current");
        provisioning.Network.Should().Be("etcd-contour");
        provisioning.Image.Should().Be("datacluster/etcdnode:test");
        provisioning.NodeBootSec.Should().Be(45);
        provisioning.PlainHost.Should().Be("local");
        provider.Current.S3CaPemPath.Should().NotBeNullOrEmpty();
        File.ReadAllText(provider.Current.S3CaPemPath!).Should().Be(validPem);
    }

    [Fact]
    public void Apply_ValidSnapshot_UpdatesProviderAndProvisioning()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var provisioning = new EtcdProvisioningOptions(
            envOptions.Docker.Mode, envOptions.Docker.Network, envOptions.Docker.Images.EtcdNode,
            "local", envOptions.Thresholds.NodeBootSec, envOptions.Thresholds.NodeDeadSec,
            envOptions.Thresholds.HealthIntervalSec, EtcdNodeEnv.RenderAgentEnv(envOptions));
        var applier = new EtcdNodeSettingsApplier(
            provider, provisioning, NullLogger<EtcdNodeSettingsApplier>.Instance);

        var applied = applier.Apply(Doc(
            (SettingsKeys.ThresholdsNodeBootSec, "45"),
            (SettingsKeys.LoopsScanIntervalSec, "3"),
            (SettingsKeys.SnapshotsIntervalMin, "120"),
            (SettingsKeys.LoopsWatchdogMultiplier, "4")));

        applied.Should().BeTrue();
        provider.Current.Thresholds.NodeBootSec.Should().Be(45, "thresholds apply immediately (next tick)");
        provider.Current.Loops.ScanIntervalSec.Should().Be(3);
        provider.Current.Snapshots.IntervalMin.Should().Be(120);
        provider.Current.Loops.Watchdog.Multiplier.Should().Be(4);
        provider.Current.Services.Services.Should().BeEmpty("the snapshot has no /settings/services keys");
        provisioning.NodeBootSec.Should().Be(45, "docker transport takes new settings at the next operation");
    }

    [Fact]
    public void Apply_ServiceCatalogLiveUpdate_SnapshotContainsDockerAndServices()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        provider.Current.Docker.Network.Should().Be("env-contour");
        provider.Current.Services.Services.Should().BeEmpty();
        var applier = new EtcdNodeSettingsApplier(
            provider, new EtcdProvisioningOptions("Plain", "c", "img", "local", 60, 300, 15, new Dictionary<string, string>()),
            NullLogger<EtcdNodeSettingsApplier>.Instance);

        var applied = applier.Apply(Doc(
            (SettingsKeys.DockerNetwork, "etcd-contour"),
            (SettingsKeys.ServiceImage("app"), "probe:dev")));

        applied.Should().BeTrue();
        var snapshot = provider.Current;
        snapshot.Docker.Network.Should().Be("etcd-contour");
        snapshot.Services.Services.Should().ContainSingle().Which.Name.Should().Be("app");
    }

    [Fact]
    public void Apply_InvalidServiceDeclaration_IsLogged_OtherServicesStored()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var logger = new CapturingLogger<EtcdNodeSettingsApplier>();
        var applier = new EtcdNodeSettingsApplier(
            provider, new EtcdProvisioningOptions("Plain", "c", "img", "local", 60, 300, 15, new Dictionary<string, string>()),
            logger);

        var applied = applier.Apply(Doc(
            (SettingsKeys.ServiceImage("broken"), ""),
            (SettingsKeys.ServiceImage("valid"), "probe:dev")));

        applied.Should().BeTrue("invalid service declaration does not reject the settings set");
        provider.Current.Services.Services.Should().ContainSingle().Which.Name.Should().Be("valid");
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
            && e.Message.Contains("service=broken")
            && e.Message.Contains("image"));
    }

    [Fact]
    public void Apply_NoServiceKeys_CatalogEmpty()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var applier = new EtcdNodeSettingsApplier(
            provider, new EtcdProvisioningOptions("Plain", "c", "img", "local", 60, 300, 15, new Dictionary<string, string>()),
            NullLogger<EtcdNodeSettingsApplier>.Instance);

        var applied = applier.Apply(Doc((SettingsKeys.ThresholdsNodeBootSec, "55")));

        applied.Should().BeTrue();
        provider.Current.Services.Services.Should().BeEmpty();
        provider.Current.Services.Invalid.Should().BeEmpty();
    }

    [Fact]
    public void Apply_InvalidWatchdogSet_Rejected_PreviousSnapshotKept()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var provisioning = new EtcdProvisioningOptions(
            "Plain", "c", "img", "local", 60, 300, 15, new Dictionary<string, string>());
        var applier = new EtcdNodeSettingsApplier(
            provider, provisioning, NullLogger<EtcdNodeSettingsApplier>.Instance);

        // scan(30) >= multiplier(2) × check(15) — watchdog-гард отвергает набор.
        var applied = applier.Apply(Doc(
            (SettingsKeys.LoopsScanIntervalSec, "30"),
            (SettingsKeys.LoopsWatchdogMultiplier, "2"),
            (SettingsKeys.LoopsWatchdogCheckIntervalSec, "15")));

        applied.Should().BeFalse();
        provider.Current.Loops.ScanIntervalSec.Should().Be(5, "invalid set is not applied, previous snapshot kept");
        provider.Current.Loops.Watchdog.Multiplier.Should().Be(2);
    }

    [Fact]
    public void Apply_InvalidRetention_Rejected()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var applier = new EtcdNodeSettingsApplier(
            provider, new EtcdProvisioningOptions("Plain", "c", "img", "local", 60, 300, 15, new Dictionary<string, string>()),
            NullLogger<EtcdNodeSettingsApplier>.Instance);

        var applied = applier.Apply(Doc(
            (SettingsKeys.SnapshotsRetentionFiles, "2"))); // RetentionFiles < 3

        applied.Should().BeFalse();
        provider.Current.Snapshots.RetentionFiles.Should().Be(3);
    }

    [Fact]
    public void Apply_S3CaPemLiveUpdate_ReachesExporter_BrokenPemRejected()
    {
        var envOptions = EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null);
        var provider = new EtcdNodeOptionsProvider(envOptions);
        var applier = new EtcdNodeSettingsApplier(
            provider, new EtcdProvisioningOptions("Plain", "c", "img", "local", 60, 300, 15, new Dictionary<string, string>()),
            NullLogger<EtcdNodeSettingsApplier>.Instance);

        // Валидный PEM: пишется в файл, путь обновляется (экспортёр читает файл).
        var validPem = SelfSignedCaPem();
        var applied = applier.Apply(Doc((SettingsKeys.S3CaPem, validPem)));
        applied.Should().BeTrue();
        provider.Current.S3CaPemPath.Should().NotBeNullOrEmpty();
        File.ReadAllText(provider.Current.S3CaPemPath!).Should().Be(validPem);

        // Битый PEM: набор отвергается, прежний путь/файл сохраняются.
        var previousPath = provider.Current.S3CaPemPath;
        var rejected = applier.Apply(Doc((SettingsKeys.S3CaPem, "not-a-pem")));
        rejected.Should().BeFalse("invalid PEM fails fast, the set is rejected");
        provider.Current.S3CaPemPath.Should().Be(previousPath);
    }

    // Минимальный self-signed CA PEM (валидный для TlsMaterial.LoadPem).
    private static string SelfSignedCaPem()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=s3-ca-live", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension(true, false, 0, true));
        using var ca = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        return ca.ExportCertificatePem();
    }

    [Fact]
    public void BuildSeedSettings_CaPemOnlyWithEnv()
    {
        var env = Env();
        var withoutCa = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        var settings = EtcdNodeEnv.BuildSeedSettings(withoutCa);
        settings.Should().ContainKey(SettingsKeys.DockerNetwork);
        settings.Should().ContainKey(SettingsKeys.Mode).WhoseValue.Should().Be("docker");
        settings.Should().NotContainKey(SettingsKeys.S3CaPem, "env ETCDNODE_S3_CA_PEM not set — key not created");

        env["ETCDNODE_S3_CA_PEM"] = "S3-CA";
        var withCa = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        EtcdNodeEnv.BuildSeedSettings(withCa)[SettingsKeys.S3CaPem].Should().Be("S3-CA");
    }

    [Fact]
    public void BuildSeedSettings_EtcdBackupPair_IsFreshIndependentHex()
    {
        var first = EtcdNodeEnv.BuildSeedSettings(
            EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null));
        var second = EtcdNodeEnv.BuildSeedSettings(
            EtcdNodeEnv.Load(k => Env().TryGetValue(k, out var v) ? v : null));

        foreach (var settings in new[] { first, second })
        {
            settings[SettingsKeys.S3WorkerEtcdBackupAccessKey].Should().MatchRegex("^[0-9a-f]{32}$");
            settings[SettingsKeys.S3WorkerEtcdBackupSecretKey].Should().MatchRegex("^[0-9a-f]{32}$");
            settings[SettingsKeys.S3WorkerEtcdBackupAccessKey]
                .Should().NotBe(settings[SettingsKeys.S3WorkerEtcdBackupSecretKey]);
        }
        first[SettingsKeys.S3WorkerEtcdBackupAccessKey]
            .Should().NotBe(second[SettingsKeys.S3WorkerEtcdBackupAccessKey]);
    }

    [Fact]
    public void BuildApiCertJson_OptionalClientCa()
    {
        var env = Env();
        env["ETCDNODE_API_TLS_CERT"] = "CERT";
        env["ETCDNODE_API_TLS_KEY"] = "KEY";
        var options = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);

        var json = EtcdNodeEnv.BuildApiCertJson(options, 1756500000);
        json.Should().Contain("\"cert_pem\":\"CERT\"");
        json.Should().NotContain("client_ca_pem", "client CA not set in env — field omitted");

        env["ETCDNODE_API_TLS_CLIENT_CA"] = "CA";
        var withCa = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        var withCaJson = EtcdNodeEnv.BuildApiCertJson(withCa, 1756500000)!;
        withCaJson.Should().Contain("\"client_ca_pem\":\"CA\"");
        withCaJson.Should().NotContain("client_ca_key_pem", "CA key is optional and omitted without env");

        env["ETCDNODE_API_TLS_CLIENT_CA_KEY"] = "CAKEY";
        var withCaKey = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        EtcdNodeEnv.BuildApiCertJson(withCaKey, 1756500000)
            .Should().Contain("\"client_ca_key_pem\":\"CAKEY\"");
    }

    [Fact]
    public void BuildApiCertJson_ContainsClientCaKeyOnlyWhenConfigured()
    {
        var env = Env();
        env["ETCDNODE_API_TLS_CERT"] = "CERT";
        env["ETCDNODE_API_TLS_KEY"] = "KEY";
        env["ETCDNODE_API_TLS_CLIENT_CA"] = "CA";
        var withoutKey = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        var withoutKeyJson = EtcdNodeEnv.BuildApiCertJson(withoutKey, 1756500000)!;

        withoutKeyJson.Should().Contain("client_ca_pem");
        withoutKeyJson.Should().NotContain("client_ca_key_pem");

        env["ETCDNODE_API_TLS_CLIENT_CA_KEY"] = "CAKEY";
        var withKey = EtcdNodeEnv.Load(k => env.TryGetValue(k, out var v) ? v : null);
        var withKeyJson = EtcdNodeEnv.BuildApiCertJson(withKey, 1756500000)!;
        withKeyJson.Should().Contain("\"client_ca_key_pem\":\"CAKEY\"");
        withKeyJson.Should().Contain("\"updated_by\":\"etcdnode-seed\"");
    }

    [Fact]
    public void ParseSeedNodes_Validates()
    {
        EtcdNodeEnv.ParseSeedNodes(k => k == "ETCDNODE_NODES" ? "3" : null).Should().Be(3);
        EtcdNodeEnv.ParseSeedNodes(k => null).Should().BeNull("declaration not written without ETCDNODE_NODES");
        var act = () => EtcdNodeEnv.ParseSeedNodes(k => k == "ETCDNODE_NODES" ? "9" : null);
        act.Should().Throw<InvalidOperationException>();
    }
}
