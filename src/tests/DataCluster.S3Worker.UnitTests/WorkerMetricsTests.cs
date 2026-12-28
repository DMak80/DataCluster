using DataCluster.S3Worker.App;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Наблюдаемость этапа 11 (arch/s3worker/08-operability.md §4):
// mesh_* (accepted/conflict/cleaned) и sync_probe_* (runs/links/pairs).
public sealed class WorkerMetricsTests
{
    [Fact]
    public void Metrics_MeshAcceptedConflictCleaned()
    {
        var metrics = new WorkerMetrics();
        metrics.MeshOperation("accepted");
        metrics.MeshOperation("accepted");
        metrics.MeshOperation("conflict");
        metrics.MeshOperation("cleaned");
        metrics.MeshOperation("unknown");

        var rendered = metrics.Render();
        rendered.Should().Contain("s3worker_mesh_operations_total{result=\"accepted\"} 2");
        rendered.Should().Contain("s3worker_mesh_operations_total{result=\"conflict\"} 1");
        rendered.Should().Contain("s3worker_mesh_operations_total{result=\"cleaned\"} 1");
        rendered.Should().NotContain("unknown");
    }

    [Fact]
    public void Metrics_SyncProbeRunsAndLinks()
    {
        var metrics = new WorkerMetrics();
        metrics.SyncProbe("runs-ok");
        metrics.SyncProbe("runs-failed");
        metrics.SyncProbe("runs-failed");
        metrics.SyncProbe("links-ok");
        metrics.SyncProbe("links-offline");

        var rendered = metrics.Render();
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"runs-ok\"} 1");
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"runs-failed\"} 2");
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"links-ok\"} 1");
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"links-offline\"} 1");
    }

    [Fact]
    public void Metrics_SyncProbePairs()
    {
        var metrics = new WorkerMetrics();
        metrics.SyncProbe("pairs-synced");
        metrics.SyncProbe("pairs-lagging");
        metrics.SyncProbe("pairs-lagging");
        metrics.SyncProbe("pairs-diverged");

        var rendered = metrics.Render();
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"pairs-synced\"} 1");
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"pairs-lagging\"} 2");
        rendered.Should().Contain("s3worker_sync_probe_total{result=\"pairs-diverged\"} 1");
    }

    [Fact]
    public void Metrics_RenderContainsCanonicalNames()
    {
        var metrics = new WorkerMetrics();
        metrics.MeshOperation("accepted");
        metrics.SyncProbe("runs-ok");

        var rendered = metrics.Render();
        rendered.Should().Contain("mesh_");
        rendered.Should().Contain("sync_probe_");
        rendered.Should().Contain("# TYPE s3worker_mesh_operations_total counter");
        rendered.Should().Contain("# TYPE s3worker_sync_probe_total counter");
        foreach (var name in new[]
                 {
                     "accepted", "conflict", "cleaned",
                     "runs-ok", "runs-failed", "links-ok", "links-offline",
                     "pairs-synced", "pairs-lagging", "pairs-diverged",
                 })
        {
            rendered.Should().Contain(name);
        }
        rendered.Should().NotContain("root-secret-value");
    }
}
