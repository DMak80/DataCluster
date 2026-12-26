using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Бюджет «не более одного структурного действия на тип за тик»
// (arch/etcdnode/processes/i-worker-reconcile.md §3).
public class WorkerReconcileBudgetTests
{
    [Fact]
    public void TryConsume_AllowsOncePerType_AndIndependentAcrossTypes()
    {
        var budget = new WorkerReconcileBudget();

        budget.TryConsume("etcdnode").Should().BeTrue();
        budget.TryConsume("etcdnode").Should().BeFalse();
        budget.TryConsume("s3worker").Should().BeTrue();
        budget.IsConsumed("etcdnode").Should().BeTrue();
        budget.IsConsumed("s3worker").Should().BeTrue();
        budget.IsConsumed("unknown").Should().BeFalse();
    }

    [Fact]
    public void Reset_ClearsAllTypes()
    {
        var budget = new WorkerReconcileBudget();
        budget.TryConsume("etcdnode").Should().BeTrue();
        budget.TryConsume("s3worker").Should().BeTrue();

        budget.Reset();

        budget.IsConsumed("etcdnode").Should().BeFalse();
        budget.IsConsumed("s3worker").Should().BeFalse();
        budget.TryConsume("etcdnode").Should().BeTrue();
        budget.TryConsume("s3worker").Should().BeTrue();
    }

    [Fact]
    public void TypeComparison_IsOrdinalCaseSensitive()
    {
        var budget = new WorkerReconcileBudget();

        budget.TryConsume("EtcdNode").Should().BeTrue();
        budget.TryConsume("etcdnode").Should().BeTrue();
        budget.IsConsumed("EtcdNode").Should().BeTrue();
        budget.IsConsumed("etcdnode").Should().BeTrue();
    }
}
