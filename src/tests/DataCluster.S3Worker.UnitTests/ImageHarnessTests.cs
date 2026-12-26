using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class ImageHarnessTests
{
    [Fact]
    public void S3Worker_Fingerprint_IsRegistered()
        => ((Action)(() => BranchImageTag.InputsFingerprint(BranchImageTag.Root, "s3worker")))
           .Should().NotThrow();

    [Fact]
    public void BranchTag_ForCurrentWorktree_IsFeatS3workerStage8()
        => BranchImageTag.Current.Should().Be("feat-s3worker-stage-8");
}
