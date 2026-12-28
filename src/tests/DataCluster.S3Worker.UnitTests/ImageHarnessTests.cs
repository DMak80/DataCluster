using System.Reflection;
using DataCluster.Shared.Core.Docker;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class ImageHarnessTests
{
    private static string ExpectedBranch => typeof(ImageHarnessTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "ExpectedBranch")
        .Value!;

    [Fact]
    public void S3Worker_Fingerprint_IsRegistered()
        => ((Action)(() => BranchImageTag.InputsFingerprint(BranchImageTag.Root, "s3worker")))
           .Should().NotThrow();

    [Fact]
    public void BranchTag_ForCurrentWorktree_MatchesCompiledBranch()
    {
        var expectedBranch = ExpectedBranch;
        var expectedTag = BranchImageName.Sanitize(expectedBranch);
        BranchImageTag.BranchFor(BranchImageTag.Root).Should().Be(expectedBranch);
        BranchImageTag.Current.Should().Be(expectedTag);
        BranchImageTag.Image("datacluster/s3worker")
            .Should().Be($"datacluster/s3worker:{expectedTag}");
    }
}
