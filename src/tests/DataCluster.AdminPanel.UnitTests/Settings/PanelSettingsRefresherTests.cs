using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelSettingsRefresherTests
{
    [Fact]
    public async Task ReadsNetwork_ViaKeysApi_AndPublishesSnapshot()
    {
        var gateway = new StubSettingsDataGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
            ["/settings/adminpanel/auth/passwordHash"] = "$sha256$x",
            ["/settings/adminpanel/tls/cert"] = "CERT",
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            NullLogger<PanelSettingsRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        gateway.LastPrefixes.Should().Equal("/settings/docker/network");
        store.Current!.Network.Should().Be("net");
        store.Current.NetworkValid.Should().BeTrue();
    }

    [Fact]
    public async Task DoesNotReadAuthOrTlsKeys_FromEtcd()
    {
        var gateway = new StubSettingsDataGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
            ["/settings/adminpanel/auth/passwordHash"] = "$sha256$x",
            ["/settings/adminpanel/tls/cert"] = "CERT",
            ["/workers/api_tls/clients/adminpanel"] = "{}",
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            NullLogger<PanelSettingsRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        gateway.LastPrefixes.Should().Equal("/settings/docker/network");
        gateway.LastPrefixes.Should().NotContain(p => p.StartsWith("/settings/adminpanel/", StringComparison.Ordinal));
        gateway.LastPrefixes.Should().NotContain(p => p.StartsWith("/workers/api_tls/", StringComparison.Ordinal));
        store.Current!.Network.Should().Be("net");
    }

    [Fact]
    public async Task FailedTick_KeepsPreviousSettings()
    {
        var gateway = new StubSettingsDataGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            NullLogger<PanelSettingsRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);
        var before = store.Current!;

        gateway.FailAll = true;
        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        store.Current.Should().BeSameAs(before);
    }

    [Fact]
    public async Task MissingNetworkKey_PublishesNullNetwork_FailClosed()
    {
        var gateway = new StubSettingsDataGateway(new Dictionary<string, string>());
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { RefreshIntervalSeconds = 1 }),
            NullLogger<PanelSettingsRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current!.Network.Should().BeNull();
        store.Current.NetworkValid.Should().BeFalse();
    }
}

/// <summary>In-memory шлюз данных API панели для юнит-тестов тика настроек.</summary>
internal sealed class StubSettingsDataGateway(IReadOnlyDictionary<string, string> keys) : IAdminPanelDataGateway
{
    public bool FailAll { get; set; }
    public IReadOnlyList<string>? LastPrefixes { get; private set; }

    public Task<Result<KeysReadResult>> ReadKeysAsync(IReadOnlyList<string> prefixes, CancellationToken ct)
    {
        LastPrefixes = prefixes;
        if (FailAll)
            return Task.FromResult(Result<KeysReadResult>.Failed(new InvalidOperationException("keys unavailable")));
        IReadOnlyList<PanelKey> items = [.. keys
            .Where(kv => prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)))
            .Select(kv => new PanelKey(kv.Key, kv.Value, 1))];
        return Task.FromResult(Result<KeysReadResult>.Success(new KeysReadResult(items, [])));
    }

    public Task<Result<IReadOnlyList<PanelMember>>> ReadMembersAsync(CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<PanelMember>>.Success([]));

    public Task<Result<IReadOnlyList<PanelAlarm>>> ReadAlarmsAsync(CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<PanelAlarm>>.Success([]));

    public Task<Result<IReadOnlyList<MaintenanceMember>>> ReadMaintenanceAsync(CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<MaintenanceMember>>.Success([]));
}
