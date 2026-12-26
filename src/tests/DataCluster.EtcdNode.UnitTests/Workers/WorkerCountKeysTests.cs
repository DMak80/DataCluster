using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Ветка /workers/counts/<type> и строковое представление целого >= 0
// (arch/etcdnode/00-etcd-contract.md §1, §6.2).
public class WorkerCountKeysTests
{
    [Fact]
    public void CountKey_UsesSingleCountsBranch_AndKnownTypes()
    {
        WorkerCountKeys.Prefix.Should().Be("/workers/counts/");
        WorkerCountKeys.CountKey("s3worker").Should().Be("/workers/counts/s3worker");
        WorkerCountKeys.CountKey("etcdnode").Should().Be("/workers/counts/etcdnode");
    }

    [Fact]
    public void TryParseCount_AcceptsNonNegativeInteger_RejectsSignSpaceFractionOverflow()
    {
        WorkerCountKeys.TryParseCount("0", out var zero).Should().BeTrue();
        zero.Should().Be(0);
        WorkerCountKeys.TryParseCount("12", out var twelve).Should().BeTrue();
        twelve.Should().Be(12);

        foreach (var raw in new[] { "-1", "+1", " 1", "1.5", "abc", "", "99999999999999999999" })
            WorkerCountKeys.TryParseCount(raw, out _).Should().BeFalse();
    }
}
