using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

public class PasswordHashTests
{
    [Fact]
    public void Compute_MatchesCanonicalSha256()
    {
        var hash = PasswordHasher.Compute("secret", "net");

        hash.Should().MatchRegex(@"^\$sha256\$[0-9a-f]{64}$");
        PasswordHasher.Matches(hash, "secret", "net").Should().BeTrue();
        PasswordHasher.Matches(hash, "secret", "other").Should().BeFalse();
    }

    [Fact]
    public void NetworkChange_ChangesHash()
    {
        PasswordHasher.Compute("secret", "a").Should().NotBe(PasswordHasher.Compute("secret", "b"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("$sha256$nothex")]
    [InlineData("$sha256$0123456789abcdef0123456789abcdef0123456789abcdef0123456789ABCDEF")]
    public void BrokenFormat_FailsClosed(string? hash)
    {
        PasswordHasher.IsCanonical(hash).Should().BeFalse();
        PasswordHasher.Matches(hash, "secret", "net").Should().BeFalse();
    }
}
