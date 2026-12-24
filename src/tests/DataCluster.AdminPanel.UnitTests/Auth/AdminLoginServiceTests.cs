using DataCluster.AdminPanel.Api.Auth;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class AdminLoginServiceTests
{
    private static AdminLoginService Make()
    {
        var settings = new PanelSettingsStore();
        settings.Replace(new PanelSettingsSnapshot("net"));
        var authenticator = new AdminAuthenticator(
            settings,
            Options.Create(new AuthOptions { PasswordHash = PasswordHasher.Compute("pw", "net") }),
            NullLogger<AdminAuthenticator>.Instance);
        return new AdminLoginService(new LoginRateLimiter(new FixedTimeProvider()), authenticator);
    }

    [Fact]
    public void CorrectPassword_Ok_WrongPassword_Invalid()
    {
        var service = Make();

        service.Login("pw", "ip").Status.Should().Be(LoginStatus.Ok);
        service.Login("bad", "ip").Status.Should().Be(LoginStatus.InvalidCredentials);
    }

    [Fact]
    public void SixthAttempt_RateLimited_AndPasswordNotAccepted()
    {
        var service = Make();
        for (var i = 0; i < 5; i++)
            service.Login("bad", "ip");

        var sixth = service.Login("pw", "ip");

        sixth.Status.Should().Be(LoginStatus.RateLimited);
        sixth.RetryAfterSeconds.Should().BeInRange(1, 60);
    }
}
