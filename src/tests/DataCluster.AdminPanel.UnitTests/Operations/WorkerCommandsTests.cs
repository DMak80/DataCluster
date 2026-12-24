using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerCommandsTests
{
    [Fact]
    public async Task EffectiveConfig_FailoverProxy_ReturnsJson()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(200, """{"source":"etcd","docker":{"mode":"docker"}}""") };
        var commands = new WorkerCommands(gateway);

        var result = await commands.EffectiveConfigAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.GetProperty("source").GetString().Should().Be("etcd");
        gateway.SendCalls.Should().ContainSingle().Which.Path.Should().Be("/api/admin-panel/config");
    }

    [Fact]
    public async Task EffectiveConfig_NoLiveEndpoints_Unavailable()
    {
        var gateway = new RecordingGateway { Throw = new WorkerApiUnavailableException("etcdnode") };
        var commands = new WorkerCommands(gateway);

        var result = await commands.EffectiveConfigAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<WorkerApiUnavailableException>();
    }
}
