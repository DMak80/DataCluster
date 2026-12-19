using DataCluster.AdminPanel.Api.Auth;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.AdminPanel.UnitTests;

public class AdminAuthenticatorTests
{
    private static AdminAuthenticator Make(PanelSettingsSnapshot? snapshot)
    {
        var store = new PanelSettingsStore();
        if (snapshot is not null)
            store.Replace(snapshot);
        return new AdminAuthenticator(store, NullLogger<AdminAuthenticator>.Instance);
    }

    [Fact]
    public void CorrectPassword_ReturnsTrue()
    {
        var hash = PasswordHasher.Compute("pw", "net");
        var auth = Make(new PanelSettingsSnapshot("net", hash, null, null, null, null, null));

        auth.Authenticate("pw").Should().BeTrue();
        auth.Authenticate("wrong").Should().BeFalse();
    }

    [Fact]
    public void MissingHashOrNetwork_FailClosed()
    {
        var hash = PasswordHasher.Compute("pw", "net");
        Make(null).Authenticate("pw").Should().BeFalse();
        Make(new PanelSettingsSnapshot(null, hash, null, null, null, null, null)).Authenticate("pw").Should().BeFalse();
        Make(new PanelSettingsSnapshot("net", "$sha256$bad", null, null, null, null, null)).Authenticate("pw").Should().BeFalse();
    }
}
