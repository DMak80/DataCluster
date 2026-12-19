using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerCommandsTests
{
    [Fact]
    public async Task Restart_TargetsSelectedAgent()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(202, null) };
        var commands = new WorkerCommands(gateway);

        var result = await commands.RestartAsync("etcd-node-2", "ops", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        gateway.SendToCalls.Should().ContainSingle().Which.Instance.Should().Be("etcd-node-2");
        gateway.SendToCalls[0].Path.Should().Be("/api/restart");
    }

    [Fact]
    public async Task Restart_NoInstance_Unavailable()
    {
        var gateway = new RecordingGateway { Throw = new WorkerApiUnavailableException("etcd-node-2") };
        var commands = new WorkerCommands(gateway);

        var result = await commands.RestartAsync("etcd-node-2", null, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<WorkerApiUnavailableException>();
    }

    [Fact]
    public async Task EffectiveConfig_FailoverProxy_ReturnsJson()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(200, """{"source":"etcd","docker":{"mode":"docker"}}""") };
        var commands = new WorkerCommands(gateway);

        var result = await commands.EffectiveConfigAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.GetProperty("source").GetString().Should().Be("etcd");
        gateway.SendCalls.Should().ContainSingle().Which.Path.Should().Be("/api/config");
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
