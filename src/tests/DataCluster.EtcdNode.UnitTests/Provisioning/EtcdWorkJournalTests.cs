using DataCluster.EtcdNode.Core.Provisioning;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Журнал фаз состава: единственный ключ /etcd/work (spec §3); старый
// /etcdworker/work не читается и не пишется.
public class EtcdWorkJournalTests
{
    [Fact]
    public async Task WriteAsync_WritesUnifiedKeyOnly()
    {
        var fake = new Fakes.FakeEtcdGateway(new Dictionary<string, string>
        {
            ["/etcdworker/work"] = """{"op":"legacy","phase":"old","instance":"x","updated_unix":1}""",
        });
        var journal = new EtcdWorkJournal(fake, ["http://localhost:2379"]);
        var phases = new List<EtcdWorkJournal.PhaseEntry>();
        journal.PhaseWritten += phases.Add;

        var result = await journal.WriteAsync("membership", "add-learner", "etcd-node-00a3-7f3c9a21b4e60d58", null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        fake.Store.Should().ContainKey("/etcd/work");
        fake.Store["/etcd/work"].Should().Contain("\"phase\":\"add-learner\"");
        fake.Store["/etcdworker/work"].Should().Contain("legacy", "legacy journal is left untouched");
        phases.Should().ContainSingle().Which.Should().Be(new EtcdWorkJournal.PhaseEntry("membership", "add-learner"));
    }
}
