using DataCluster.Shared.Core.Docker;

namespace DataCluster.Shared.Core.UnitTests;

public sealed class BranchImageNameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FromEnvironment_Empty_FallsBackToDev(string? raw)
        => BranchImageName.FromEnvironment(raw).Should().Be("dev");

    [Theory]
    [InlineData("feat-s3worker-stage-3", "feat-s3worker-stage-3")]
    [InlineData("feature/foo+bar", "feature-foo-bar")]
    [InlineData("/weird?branch", "weird-branch")]
    [InlineData("A.B_1", "A.B_1")]
    public void Sanitize_ReplacesInvalidCharsAndTrimsLeadingSeparators(string branch, string expected)
        => BranchImageName.Sanitize(branch).Should().Be(expected);

    [Fact]
    public void Sanitize_TruncatesToDockerTagLimit()
        => BranchImageName.Sanitize(new string('a', 200)).Should().HaveLength(128);

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("...")]
    public void Sanitize_NoValidChars_FailsFast(string branch)
        => FluentActions.Invoking(() => BranchImageName.Sanitize(branch))
            .Should().Throw<InvalidOperationException>();

    [Fact]
    public void For_UsesExplicitTagOrDefault()
    {
        BranchImageName.For("datacluster/etcdnode", "feat-x").Should().Be("datacluster/etcdnode:feat-x");
        BranchImageName.For("datacluster/etcdnode", BranchImageName.DefaultTag)
            .Should().Be("datacluster/etcdnode:dev");
    }
}
