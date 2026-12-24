using System.Text.Json;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

public class AdminPanelDataGatewayTests
{
    [Fact]
    public async Task ReadKeys_PostsPrefixesBodyAndParses()
    {
        var gateway = new RecordingGateway
        {
            Result = new WorkerApiResult(200,
                """{"items":[{"key":"/a","value_b64":"eA==","mod_revision":2},{"key":"/b","error":"secret"}]}"""),
        };
        var client = new AdminPanelDataGateway(gateway);
        var ct = TestContext.Current.CancellationToken;

        var result = await client.ReadKeysAsync(["/a", "/b"], ct);

        gateway.SendCalls.Should().ContainSingle();
        gateway.SendCalls[0].Method.Should().Be(HttpMethod.Post);
        gateway.SendCalls[0].Path.Should().Be("/api/admin-panel/keys");
        JsonSerializer.Serialize(gateway.SendCalls[0].Body).Should().Be("""{"prefixes":["/a","/b"]}""");
        gateway.SendCalls[0].RequestedBy.Should().BeNull();
        result.IsSuccess.Should().BeTrue();
        result.Value.Items.Should().ContainSingle();
        result.Value.Items[0].Key.Should().Be("/a");
        result.Value.Items[0].Value.Should().Be("x");
        result.Value.Items[0].ModRevision.Should().Be(2);
        result.Value.Errors.Should().ContainSingle();
        result.Value.Errors[0].Key.Should().Be("/b");
    }

    [Fact]
    public async Task ReadMembers_GetsClusterMembers()
    {
        var gateway = new RecordingGateway
        {
            Result = new WorkerApiResult(200,
                """{"members":[{"id":"2a","name":"n1","peer_urls":["p"],"client_urls":["c"],"is_learner":true}]}"""),
        };
        var client = new AdminPanelDataGateway(gateway);

        var result = await client.ReadMembersAsync(CancellationToken.None);

        gateway.SendCalls.Should().ContainSingle();
        gateway.SendCalls[0].Method.Should().Be(HttpMethod.Get);
        gateway.SendCalls[0].Path.Should().Be("/api/admin-panel/cluster/members");
        gateway.SendCalls[0].Body.Should().BeNull();
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle();
        result.Value[0].Id.Should().Be(42);
        result.Value[0].Name.Should().Be("n1");
        result.Value[0].IsLearner.Should().BeTrue();
    }

    [Fact]
    public async Task ReadAlarms_GetsClusterAlarms()
    {
        var gateway = new RecordingGateway
        {
            Result = new WorkerApiResult(200, """{"alarms":[{"member_id":"2a","alarm":"NOSPACE"}]}"""),
        };
        var client = new AdminPanelDataGateway(gateway);

        var result = await client.ReadAlarmsAsync(CancellationToken.None);

        gateway.SendCalls.Should().ContainSingle();
        gateway.SendCalls[0].Method.Should().Be(HttpMethod.Get);
        gateway.SendCalls[0].Path.Should().Be("/api/admin-panel/cluster/alarms");
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle();
        result.Value[0].MemberId.Should().Be(42);
        ((int)result.Value[0].Type).Should().Be(1);
    }

    [Fact]
    public async Task ReadMaintenance_GetsClusterMaintenance()
    {
        var gateway = new RecordingGateway
        {
            Result = new WorkerApiResult(200,
                """{"members":[{"id":"2a","endpoint":"https://a:2379","reachable":true,"version":"3.5","db_size":10,"leader":true,"raft_term":2,"errors":[]}]}"""),
        };
        var client = new AdminPanelDataGateway(gateway);

        var result = await client.ReadMaintenanceAsync(CancellationToken.None);

        gateway.SendCalls.Should().ContainSingle();
        gateway.SendCalls[0].Method.Should().Be(HttpMethod.Get);
        gateway.SendCalls[0].Path.Should().Be("/api/admin-panel/cluster/maintenance");
        gateway.SendCalls[0].Body.Should().BeNull();
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle();
        result.Value[0].Endpoint.Should().Be("https://a:2379");
        result.Value[0].Leader.Should().BeTrue();
        result.Value[0].RaftTerm.Should().Be(2UL);
    }

    [Fact]
    public async Task Non2xx_ReturnsFailedWithStatusInMessage()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(503, "problem") };
        var client = new AdminPanelDataGateway(gateway);

        var result = await client.ReadMembersAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<InvalidOperationException>();
        result.Error!.Message.Should().Contain("GET /api/admin-panel/cluster/members");
        result.Error.Message.Should().Contain("HTTP 503");
        result.Error.Message.Should().NotContain("problem");
    }

    [Fact]
    public async Task MalformedBody_ReturnsFailed()
    {
        var gateway = new RecordingGateway { Result = new WorkerApiResult(200, "{}") };
        var client = new AdminPanelDataGateway(gateway);

        var result = await client.ReadMembersAsync(CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<InvalidOperationException>();
        result.Error!.Message.Should().Contain("malformed response");
    }

    [Fact]
    public async Task Unavailable_ReturnsFailedWithSameException()
    {
        var exception = new WorkerApiUnavailableException("etcdnode");
        var gateway = new RecordingGateway { Throw = exception };
        var client = new AdminPanelDataGateway(gateway);

        var result = await client.ReadKeysAsync(["/a"], CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(exception);
    }
}
