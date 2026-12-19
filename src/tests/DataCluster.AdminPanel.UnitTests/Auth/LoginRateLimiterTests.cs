using DataCluster.AdminPanel.Api.Auth;

namespace DataCluster.AdminPanel.UnitTests;

public class LoginRateLimiterTests
{
    [Fact]
    public void FiveAttemptsAllowed_SixthRateLimited()
    {
        var time = new FixedTimeProvider();
        var limiter = new LoginRateLimiter(time);

        Enumerable.Range(0, 5).Select(_ => limiter.TryAcquire("ip").Allowed).Should().OnlyContain(ok => ok);
        var sixth = limiter.TryAcquire("ip");

        sixth.Allowed.Should().BeFalse();
        sixth.RetryAfterSeconds.Should().BeInRange(1, 60);
    }

    [Fact]
    public void WindowReset_NewAttemptsAllowed()
    {
        var time = new FixedTimeProvider();
        var limiter = new LoginRateLimiter(time);
        Enumerable.Range(0, 6).ToList().ForEach(_ => limiter.TryAcquire("ip"));

        time.Utc += TimeSpan.FromSeconds(61);

        limiter.TryAcquire("ip").Allowed.Should().BeTrue();
    }
}
