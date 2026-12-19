using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdMapperTests
{
    [Fact]
    public void MapsEndpointsMembersAlarmsAndDomain()
    {
        var at = DateTimeOffset.UtcNow;
        var snapshot = TestSnapshots.Healthy(at) with
        {
            EtcdStatus = TestSnapshots.HealthyEtcd(at, alive: 1, total: 2) with
            {
                Alarms = [new EtcdAlarm(42, EtcdAlarmType.NoSpace)],
            },
        };

        var dto = EtcdMapper.Map(snapshot);

        dto.Endpoints.Should().HaveCount(2);
        dto.Members.Should().ContainSingle().Which.IsLeader.Should().BeTrue();
        dto.Alarms.Should().ContainSingle().Which.Type.Should().Be("nospace");
        dto.DeclaredNodes.Should().Be(3);
        dto.Nodes.Should().HaveCount(3);
        dto.Snapshots!.State.Should().Be("OK");
    }
}
