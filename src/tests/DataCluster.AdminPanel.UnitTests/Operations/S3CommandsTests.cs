using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests.Operations;

/// <summary>До первого снапшота GET /api/s3/* обязан вернуть 503 (arch/adminpanel/03-panels.md §1).</summary>
public class S3CommandsTests
{
    private static S3Commands CommandsWithoutSnapshot()
        => new(new UnreachableChannel2(), new SnapshotStore());

    [Fact]
    public void ListAsync_WithoutSnapshot_FailsWithSnapshotNotReady()
    {
        var result = CommandsWithoutSnapshot().ListAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<S3SnapshotNotReadyException>();
    }

    [Fact]
    public void GetAsync_WithoutSnapshot_FailsWithSnapshotNotReady()
    {
        var result = CommandsWithoutSnapshot().GetAsync("backups");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<S3SnapshotNotReadyException>();
    }

    private sealed class UnreachableChannel2 : IChannel2S3WorkerClient
    {
        public Task<WorkerApiResult> SendAsync(
            HttpMethod method, string path, object? body, CancellationToken ct)
            => throw new InvalidOperationException("channel 2 must not be called without a snapshot");
    }
}
