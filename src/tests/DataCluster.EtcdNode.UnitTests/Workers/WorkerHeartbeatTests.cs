using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Формат координационной отметки {"address","leader_claim","unix","updated_unix"}
// (arch/etcdnode/00-etcd-contract.md §1).
public class WorkerHeartbeatTests
{
    [Fact]
    public void TryParse_RejectsNonHttpsOrHostlessAddress_AndMissingOrNonPositiveFields()
    {
        var valid = WorkerHeartbeat.TryParse(
            """{"address":"https://node1:8080","leader_claim":true,"unix":100,"updated_unix":101}""");
        valid.Should().NotBeNull();
        valid!.Address.Should().Be("https://node1:8080");
        valid.LeaderClaim.Should().BeTrue();
        valid.Unix.Should().Be(100);
        valid.UpdatedUnix.Should().Be(101);

        foreach (var json in new[]
                 {
                     """{"address":"http://node1:8080","leader_claim":true,"unix":100,"updated_unix":101}""",
                     """{"address":"https://","leader_claim":true,"unix":100,"updated_unix":101}""",
                     """{"address":"","leader_claim":true,"unix":100,"updated_unix":101}""",
                     """{"address":"https://node1:8080","leader_claim":"true","unix":100,"updated_unix":101}""",
                     """{"address":"https://node1:8080","leader_claim":true,"unix":0,"updated_unix":101}""",
                     """{"address":"https://node1:8080","leader_claim":true,"unix":100,"updated_unix":-1}""",
                     """{"address":"https://node1:8080","leader_claim":true,"unix":100}""",
                     """{"address":"https://node1:8080",""",
                 })
        {
            WorkerHeartbeat.TryParse(json).Should().BeNull(json);
        }

        var serialized = valid.ToJson();
        serialized.Should().Contain("\"address\":\"https://node1:8080\"");
        serialized.Should().Contain("\"leader_claim\":true");
        serialized.Should().Contain("\"unix\":100");
        serialized.Should().Contain("\"updated_unix\":101");
    }
}
