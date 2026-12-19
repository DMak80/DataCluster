// Хэш пароля панели: конкатенация UTF-8(password + network), формат
// $sha256$<lowercase hex> (arch/etcdnode/00-etcd-contract.md §7).
public class PasswordHashTests
{
    [Fact]
    public void Password_Default_IsEmpty_AndValidateAllowsIt()
    {
        var parameters = new StartupParameters();
        parameters.Password.Should().BeEmpty();
        parameters.Validate().Should().BeNull("PUT /api/startup допускает пустой пароль");
    }

    [Fact]
    public void Compute_UsesUtf8PasswordPlusNetwork()
    {
        PasswordHasher.Compute("secret", "dc-net").Should().Be(
            "$sha256$74b6e046c1dfe4111233e862d1b0d4ed02ee5f63fcec399a37475589be46aac8");
    }

    [Fact]
    public void Compute_ChangesWithPasswordOrNetwork()
    {
        var baseHash = PasswordHasher.Compute("secret", "dc-net");
        PasswordHasher.Compute("secret2", "dc-net").Should().NotBe(baseHash);
        PasswordHasher.Compute("secret", "dc-net-2").Should().NotBe(baseHash);
    }

    [Fact]
    public void Compute_KeepsHexLowercaseAndPrefix()
    {
        var hash = PasswordHasher.Compute("пароль", "сеть");
        hash.Should().StartWith("$sha256$");
        hash["$sha256$".Length..].Should().MatchRegex("^[0-9a-f]{64}$");
    }
}
