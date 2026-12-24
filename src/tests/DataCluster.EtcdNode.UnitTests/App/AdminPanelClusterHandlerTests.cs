using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.App;

// GET /api/admin-panel/cluster/* (arch/etcdnode/07-api.md §2): members,
// alarms и maintenance читают локальный etcd через gateway агента; форматы,
// hex id, порядок и частичный отказ maintenance (reachable=false в 200).
public class AdminPanelClusterHandlerTests
{
    [Fact]
    public async Task Members_MapsAndSortsById_HexLowercase()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Members.Add(new EtcdMember(
            0x100, "c", ["http://c-peer:2380"], ["http://c-client:2379"]));
        fake.Members.Add(new EtcdMember(
            0x1a, null, ["http://learner-peer:2380"], ["http://learner-client:2379"], IsLearner: true));
        fake.Members.Add(new EtcdMember(
            0x0b, "b", ["http://b-peer:2380"], ["http://b-client:2379"]));
        var handler = new AdminPanelClusterHandler(fake);

        var result = await handler.MembersAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Members.Should().HaveCount(3);
        result.Value.Members.Select(m => m.Id).Should().Equal("b", "1a", "100");
        result.Value.Members.Select(m => m.Name).Should().Equal("b", "", "c");
        result.Value.Members.Select(m => m.IsLearner).Should().Equal(false, true, false);
        result.Value.Members[0].PeerUrls.Should().Equal("http://b-peer:2380");
        result.Value.Members[0].ClientUrls.Should().Equal("http://b-client:2379");
        result.Value.Members[1].PeerUrls.Should().Equal("http://learner-peer:2380");
        result.Value.Members[1].ClientUrls.Should().Equal("http://learner-client:2379");
        result.Value.Members[2].PeerUrls.Should().Equal("http://c-peer:2380");
        result.Value.Members[2].ClientUrls.Should().Equal("http://c-client:2379");
        fake.MemberListEndpoints.Should().Equal(EtcdDomainKeys.LocalEndpoint);
    }

    [Fact]
    public async Task Members_GatewayFailure_ReturnsFailedWithSameError()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdHttpException("http://localhost:2379", 503, "down");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { MemberListError = error };
        var handler = new AdminPanelClusterHandler(fake);

        var result = await handler.MembersAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    [Fact]
    public async Task Alarms_MapsTypesAndSorts_ByMemberIdThenType()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Alarms.Add(new EtcdAlarm(0x10, EtcdAlarmType.Corrupt));
        fake.Alarms.Add(new EtcdAlarm(0x2, EtcdAlarmType.NoSpace));
        fake.Alarms.Add(new EtcdAlarm(0x2, EtcdAlarmType.None));
        fake.Alarms.Add(new EtcdAlarm(0x1, EtcdAlarmType.NoSpace));
        var handler = new AdminPanelClusterHandler(fake);

        var result = await handler.AlarmsAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Alarms.Select(a => a.MemberId).Should().Equal("1", "2", "2", "10");
        result.Value.Alarms.Select(a => a.Alarm).Should().Equal("NOSPACE", "NONE", "NOSPACE", "CORRUPT");
        fake.AlarmEndpoints.Should().Equal(EtcdDomainKeys.LocalEndpoint);
    }

    [Fact]
    public async Task Alarms_GatewayFailure_ReturnsFailedWithSameError()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdUnreachableException("etcd down");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { AlarmError = error };
        var handler = new AdminPanelClusterHandler(fake);

        var result = await handler.AlarmsAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    [Fact]
    public async Task Maintenance_ProbesEachMemberStatus_ReportsReachableAndErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeEtcdGateway(new Dictionary<string, string>());
        fake.Members.Add(new EtcdMember(2, "node2", [], []));
        fake.Members.Add(new EtcdMember(1, "node1", [], []));
        fake.Members.Add(new EtcdMember(3, "", [], []));
        fake.Members.Add(new EtcdMember(4, "node4", [], []));
        fake.StatusHandler = endpoint => endpoint switch
        {
            "http://node1:2379" => Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload("3.5.21", 2048, 1, 10, 5, 7)),
            "http://node2:2379" => Result<EtcdStatusPayload>.Failed(
                new EtcdUnreachableException("down")),
            "http://node4:2379" => Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload("3.5.21", 1024, 1, 11, 5, 8)),
            _ => throw new InvalidOperationException(endpoint),
        };
        var handler = new AdminPanelClusterHandler(fake);

        var result = await handler.MaintenanceAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Members.Should().HaveCount(4);
        result.Value.Members.Select(m => m.Id).Should().Equal("1", "2", "3", "4");

        var node1 = result.Value.Members[0];
        node1.Endpoint.Should().Be("http://node1:2379");
        node1.Reachable.Should().BeTrue();
        node1.Version.Should().Be("3.5.21");
        node1.DbSize.Should().Be(2048);
        node1.Leader.Should().BeTrue();
        node1.RaftTerm.Should().Be(5UL);
        node1.Errors.Should().BeEmpty();

        var node2 = result.Value.Members[1];
        node2.Endpoint.Should().Be("http://node2:2379");
        node2.Reachable.Should().BeFalse();
        node2.Version.Should().BeEmpty();
        node2.DbSize.Should().Be(0);
        node2.Leader.Should().BeFalse();
        node2.RaftTerm.Should().Be(0UL);
        node2.Errors.Should().Equal("down");

        var unnamed = result.Value.Members[2];
        unnamed.Endpoint.Should().BeEmpty();
        unnamed.Reachable.Should().BeFalse();
        unnamed.Version.Should().BeEmpty();
        unnamed.DbSize.Should().Be(0);
        unnamed.Leader.Should().BeFalse();
        unnamed.RaftTerm.Should().Be(0UL);
        unnamed.Errors.Should().Equal("member name is empty");

        var node4 = result.Value.Members[3];
        node4.Endpoint.Should().Be("http://node4:2379");
        node4.Reachable.Should().BeTrue();
        node4.Version.Should().Be("3.5.21");
        node4.DbSize.Should().Be(1024);
        node4.Leader.Should().BeFalse();
        node4.RaftTerm.Should().Be(5UL);
        node4.Errors.Should().BeEmpty();

        fake.MemberListEndpoints.Should().Equal(EtcdDomainKeys.LocalEndpoint);
        fake.StatusEndpoints.Should().Equal(
            "http://node1:2379", "http://node2:2379", "http://node4:2379");
    }

    [Fact]
    public async Task Maintenance_MemberListFailure_ReturnsFailedWithSameError()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = new EtcdUnreachableException("etcd down");
        var fake = new FakeEtcdGateway(new Dictionary<string, string>()) { MemberListError = error };
        var handler = new AdminPanelClusterHandler(fake);

        var result = await handler.MaintenanceAsync(ct);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
        fake.StatusEndpoints.Should().BeEmpty();
    }
}
