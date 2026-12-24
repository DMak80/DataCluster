using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class PanelSettingsRefresherTests
{
    [Fact]
    public async Task ReadsSettings_AndPublishesSnapshot()
    {
        var (panelPem, panelKey) = TestPki.SelfSigned("panel");
        var hash = PasswordHasher.Compute("pw", "net");
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
            ["/settings/adminpanel/auth/passwordHash"] = hash,
            ["/settings/adminpanel/tls/cert"] = panelPem,
            ["/settings/adminpanel/tls/key"] = panelKey,
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            NullLogger<PanelSettingsRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current!.Network.Should().Be("net");
        store.Current.PasswordHashValid.Should().BeTrue();
        store.Current.PanelCertPem.Should().Be(panelPem);
        store.Current.PanelKeyPem.Should().Be(panelKey);
    }

    [Fact]
    public async Task DoesNotReadOwnClientKey_FromEtcd()
    {
        var (panelPem, panelKey) = TestPki.SelfSigned("panel");
        var hash = PasswordHasher.Compute("pw", "net");
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
            ["/settings/adminpanel/auth/passwordHash"] = hash,
            ["/settings/adminpanel/tls/cert"] = panelPem,
            ["/settings/adminpanel/tls/key"] = panelKey,
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            NullLogger<PanelSettingsRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current!.Network.Should().Be("net");
        gateway.GetCalls.Should().NotContain("/workers/api_tls/clients/adminpanel");
    }

    [Fact]
    public async Task FailedTick_KeepsPreviousSettings()
    {
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            NullLogger<PanelSettingsRefresher>.Instance);
        await refresher.RefreshOnceAsync(CancellationToken.None);
        var before = store.Current!;

        gateway.FailAll = true;
        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        store.Current.Should().BeSameAs(before);
    }
}
