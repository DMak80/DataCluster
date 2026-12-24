// Дефолты формы и ПОЛНЫЙ список StartupDefaults — значения канона 1:1
// (arch/etcdnode/00-etcd-contract.md §5; arch/startup-panel/03-startup-process.md).
public class StartupParametersDefaultsTests
{
    [Fact]
    public void Defaults_AreCanonical()
    {
        var parameters = new StartupParameters();
        parameters.Network.Should().Be("datacluster-contour");
        parameters.NodeCount.Should().Be(3);
        parameters.TlsMode.Should().Be(StartupTlsMode.Generate);
        parameters.Password.Should().BeEmpty();
        parameters.EtcdPassword.Should().BeEmpty();
    }

    [Fact]
    public void NodeCount_Range_IsEnforced()
    {
        new StartupParameters { NodeCount = 0 }.Validate().Should().NotBeNull();
        new StartupParameters { NodeCount = 8 }.Validate().Should().NotBeNull();
        new StartupParameters { NodeCount = 1 }.Validate().Should().BeNull();
        new StartupParameters { NodeCount = 7 }.Validate().Should().BeNull();
    }

    [Fact]
    public void EmptyNetwork_IsRejected()
        => new StartupParameters { Network = "" }.Validate().Should().NotBeNull();

    // Полный перечень дефолтов канона — дрейф от 00-etcd-contract.md §5 недопустим.
    [Fact]
    public void StartupDefaults_MatchCanon()
    {
        StartupDefaults.Mode.Should().Be("docker");
        StartupDefaults.PlainHostName.Should().Be("local");
        StartupDefaults.PlainHostEndpoint.Should().Be("unix:///var/run/docker.sock");
        StartupDefaults.Image.Should().Be("datacluster/etcdnode:dev");

        StartupDefaults.ThresholdsNodeBootSec.Should().Be(100);
        StartupDefaults.ThresholdsNodeDeadSec.Should().Be(300);
        StartupDefaults.ThresholdsHealthIntervalSec.Should().Be(15);

        StartupDefaults.LoopsScanIntervalSec.Should().Be(5);
        StartupDefaults.LoopsKeepaliveSec.Should().Be(5);
        StartupDefaults.LoopsWatchdogEnabled.Should().BeTrue();
        StartupDefaults.LoopsWatchdogMultiplier.Should().Be(2);
        StartupDefaults.LoopsWatchdogCheckIntervalSec.Should().Be(15);

        StartupDefaults.SnapshotsIntervalMin.Should().Be(60);
        StartupDefaults.SnapshotsMinIntervalSec.Should().Be(5);
        StartupDefaults.SnapshotsRetryIntervalSec.Should().Be(300);
        StartupDefaults.SnapshotsTimeoutSec.Should().Be(30);
        StartupDefaults.SnapshotsRetentionFiles.Should().Be(3);
        StartupDefaults.SnapshotsRetentionObjects.Should().Be(3);
        StartupDefaults.SnapshotsMaintenanceIntervalMin.Should().Be(60);
    }
}
