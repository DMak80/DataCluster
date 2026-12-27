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

    [Fact]
    public async Task ServerCert_EtcdNode_Returns404_WithoutAgentCall()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(200, """{"type":"etcdnode","generated":true,"items":[]}""") };
        var commands = new WorkerCommands(gateway);

        var post = await commands.PostServerCertAsync("etcdnode", CancellationToken.None);
        var get = await commands.GetServerCertAsync("etcdnode", CancellationToken.None);

        post.IsSuccess.Should().BeFalse();
        post.Error.Should().BeOfType<WorkerProblemDetails>()
            .Which.StatusCode.Should().Be(404);
        get.IsSuccess.Should().BeFalse();
        get.Error.Should().BeOfType<WorkerProblemDetails>()
            .Which.StatusCode.Should().Be(404);
        gateway.SendCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task ServerCert_S3Worker_ProxiesToChannel1()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(200, """{"type":"s3worker","generated":true,"items":[]}""") };
        var commands = new WorkerCommands(gateway);

        var post = await commands.PostServerCertAsync("s3worker", CancellationToken.None);
        var get = await commands.GetServerCertAsync("s3worker", CancellationToken.None);

        post.IsSuccess.Should().BeTrue();
        get.IsSuccess.Should().BeTrue();
        gateway.SendCalls.Should().HaveCount(2);
        gateway.SendCalls[0].Method.Should().Be(HttpMethod.Post);
        gateway.SendCalls[0].Path.Should().Be("/api/admin-panel/workers/s3worker/server-cert");
        gateway.SendCalls[1].Method.Should().Be(HttpMethod.Get);
        gateway.SendCalls[1].Path.Should().Be("/api/admin-panel/workers/s3worker/server-cert");
    }
}
