using System.Text.Json;
using DataCluster.AdminPanel.Api.Operations;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdConfigCommandsTests
{
    [Fact]
    public async Task ValidNodes_ProxiesToAgent()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(200, """{"nodes":3}""") };
        var commands = new EtcdConfigCommands(gateway);

        var result = await commands.ApplyNodesAsync(3, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Nodes.Should().Be(3);
        gateway.SendCalls.Should().ContainSingle();
        gateway.SendCalls[0].Method.Should().Be(HttpMethod.Put);
        gateway.SendCalls[0].Path.Should().Be("/api/etcd/config");
        JsonSerializer.Serialize(gateway.SendCalls[0].Body).Should().Be("""{"nodes":3}""");
    }

    [Fact]
    public async Task InvalidNodes_DoesNotReachGateway()
    {
        var gateway = new RecordingGateway();
        var commands = new EtcdConfigCommands(gateway);

        var result = await commands.ApplyNodesAsync(8, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<InvalidNodesException>();
        gateway.SendCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task AgentConflict_IsProxiedWithStatusCode()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(409, """{"title":"no quorum"}""") };
        var commands = new EtcdConfigCommands(gateway);

        var result = await commands.ApplyNodesAsync(2, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<WorkerProblemDetails>()
            .Which.StatusCode.Should().Be(409);
    }
}

internal sealed class RecordingGateway : IWorkerApiGateway
{
    public sealed record SendCall(HttpMethod Method, string Path, object? Body, string? RequestedBy);
    public sealed record SendToCall(string Instance, HttpMethod Method, string Path, object? Body);

    public List<SendCall> SendCalls { get; } = [];
    public List<SendToCall> SendToCalls { get; } = [];
    public WorkerApiResult? Result { get; set; }
    public Exception? Throw { get; set; }

    public Task<WorkerApiResult> SendAsync(
        HttpMethod method, string path, object? body, string? requestedBy, CancellationToken ct)
    {
        SendCalls.Add(new(method, path, body, requestedBy));
        if (Throw is not null)
            throw Throw;
        return Task.FromResult(Result ?? new WorkerApiResult(200, "{}"));
    }

    public Task<WorkerApiResult> SendToAsync(
        string instanceId, HttpMethod method, string path, object? body, string? requestedBy, CancellationToken ct)
    {
        SendToCalls.Add(new(instanceId, method, path, body));
        if (Throw is not null)
            throw Throw;
        return Task.FromResult(Result ?? new WorkerApiResult(202, null));
    }
}
