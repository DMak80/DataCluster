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
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var hash = PasswordHasher.Compute("pw", "net");
        var gateway = new StubEtcdGateway(new Dictionary<string, string>
        {
            ["/settings/docker/network"] = "net",
            ["/settings/adminpanel/auth/passwordHash"] = hash,
            ["/workers/api_tls/clients/adminpanel"] = SnapshotRefresherTests.CertJson(clientPem, clientKey, null),
        });
        var store = new PanelSettingsStore();
        var refresher = new PanelSettingsRefresher(
            gateway, store, Options.Create(new EtcdOptions { Endpoints = ["http://etcd:2379"] }),
            NullLogger<PanelSettingsRefresher>.Instance);

        var result = await refresher.RefreshOnceAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        store.Current!.Network.Should().Be("net");
        store.Current.PasswordHashValid.Should().BeTrue();
        store.Current.OwnClientMaterialValid.Should().BeTrue();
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
