using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Три канонические метки атрибуции и распознавание legacy etcdnode=member
// (arch/etcdnode/11-workers.md §3).
public class WorkerAttributionTests
{
    [Fact]
    public void LabelsFor_ContainsThreeCanonicalLabels_AndLegacyOnlyForEtcdnode()
    {
        var s3 = WorkerAttribution.LabelsFor("s3worker", "w1");
        s3.Should().HaveCount(3);
        s3["datacluster.managed"].Should().Be("true");
        s3["datacluster.worker.type"].Should().Be("s3worker");
        s3["datacluster.worker.instance"].Should().Be("w1");

        var etcd = WorkerAttribution.LabelsFor("etcdnode", "n1");
        etcd.Should().HaveCount(4);
        etcd["datacluster.managed"].Should().Be("true");
        etcd["datacluster.worker.type"].Should().Be("etcdnode");
        etcd["datacluster.worker.instance"].Should().Be("n1");
        etcd["etcdnode"].Should().Be("member");
    }

    [Fact]
    public void IsAttributed_RequiresAllThreeLabels_AndMatchingTypeOrInstance()
    {
        var full = WorkerAttribution.LabelsFor("s3worker", "w1");
        WorkerAttribution.IsAttributed(full, "s3worker", "w1").Should().BeTrue();
        WorkerAttribution.IsAttributed(full, "s3worker").Should().BeTrue();

        WorkerAttribution.IsAttributed(full, "etcdnode", "w1").Should().BeFalse();
        WorkerAttribution.IsAttributed(full, "s3worker", "w2").Should().BeFalse();
        WorkerAttribution.IsAttributed(null, "s3worker").Should().BeFalse();

        foreach (var missing in new[]
                 {
                     "datacluster.managed", "datacluster.worker.type", "datacluster.worker.instance",
                 })
        {
            var partial = new Dictionary<string, string>(full);
            partial.Remove(missing);
            WorkerAttribution.IsAttributed(partial, "s3worker", "w1").Should().BeFalse();
        }
    }

    [Fact]
    public void IsLegacyEtcdNode_RecognisesExistingManagedNodeLabel_NotSeedOrForeign()
    {
        WorkerAttribution.IsLegacyEtcdNode(new Dictionary<string, string> { ["etcdnode"] = "member" })
            .Should().BeTrue();
        WorkerAttribution.IsLegacyEtcdNode(null).Should().BeFalse();
        WorkerAttribution.IsLegacyEtcdNode(new Dictionary<string, string>()).Should().BeFalse();
        WorkerAttribution.IsLegacyEtcdNode(new Dictionary<string, string> { ["etcdnode"] = "other" })
            .Should().BeFalse();
    }
}
