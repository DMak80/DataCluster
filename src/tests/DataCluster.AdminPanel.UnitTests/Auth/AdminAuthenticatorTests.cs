using DataCluster.AdminPanel.Api.Auth;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class AdminAuthenticatorTests
{
    private static AdminAuthenticator Make(PanelSettingsSnapshot? snapshot, string? passwordHash)
    {
        var store = new PanelSettingsStore();
        if (snapshot is not null)
            store.Replace(snapshot);
        return new AdminAuthenticator(
            store,
            Options.Create(new AuthOptions { PasswordHash = passwordHash }),
            NullLogger<AdminAuthenticator>.Instance);
    }

    [Fact]
    public void CorrectPassword_ReturnsTrue()
    {
        var hash = PasswordHasher.Compute("pw", "net");
        var auth = Make(new PanelSettingsSnapshot("net"), hash);

        auth.Authenticate("pw").Should().BeTrue();
        auth.Authenticate("wrong").Should().BeFalse();
    }

    [Fact]
    public void MissingHashOrNetwork_FailClosed()
    {
        var hash = PasswordHasher.Compute("pw", "net");
        Make(null, hash).Authenticate("pw").Should().BeFalse();
        Make(new PanelSettingsSnapshot("net"), null).Authenticate("pw").Should().BeFalse();
        Make(new PanelSettingsSnapshot("net"), "$sha256$bad").Authenticate("pw").Should().BeFalse();
        Make(new PanelSettingsSnapshot(null), hash).Authenticate("pw").Should().BeFalse();
    }
}
