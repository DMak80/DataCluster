using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Workers;

namespace DataCluster.AdminPanel.UnitTests;

/// <summary>Проверка отбора активных адресов с failover (arch/adminpanel/processes/m-worker-address-failover.md).</summary>
public class WorkerAddressSelectorTests
{
    private readonly WorkerAddressSelector _selector = new();

    [Fact]
    public void Select_KeepsOnlyActiveHttpsAddresses_InOrdinalOrder()
    {
        var items = new[]
        {
            new WorkerAddressStatusItem("b", "https://s3worker-b:8080", WorkerAddressStatus.Active, false, 10),
            new WorkerAddressStatusItem("a", "https://s3worker-a:8080", WorkerAddressStatus.Active, true, 11),
            new WorkerAddressStatusItem("c", "https://s3worker-c:8080", WorkerAddressStatus.Stale, false, 20),
            new WorkerAddressStatusItem("d", "https://s3worker-d:8080", WorkerAddressStatus.Unreachable, false, 30),
        };

        _selector.Select(items).Should().Equal(
            new ActiveWorkerAddress("a", "https://s3worker-a:8080"),
            new ActiveWorkerAddress("b", "https://s3worker-b:8080"));
        _selector.FirstOrDefault(items).Should().Be(
            new ActiveWorkerAddress("a", "https://s3worker-a:8080"));
    }

    [Fact]
    public void Select_ReturnsEmpty_WhenNoActiveItems()
    {
        var stale = new[]
        {
            new WorkerAddressStatusItem("c", "https://s3worker-c:8080", WorkerAddressStatus.Stale, false, 20),
            new WorkerAddressStatusItem("d", "https://s3worker-d:8080", WorkerAddressStatus.Unreachable, false, 30),
        };

        _selector.Select(stale).Should().BeEmpty();
        _selector.FirstOrDefault(stale).Should().BeNull();
        _selector.Select([]).Should().BeEmpty();
        _selector.FirstOrDefault([]).Should().BeNull();
    }

    [Fact]
    public void Select_SkipsInvalidHttpsUrl_EvenWhenActive()
    {
        var items = new[]
        {
            new WorkerAddressStatusItem("a", "https://", WorkerAddressStatus.Active, false, 10),
            new WorkerAddressStatusItem("b", "https://s3worker-b:8080", WorkerAddressStatus.Active, false, 11),
        };

        _selector.Select(items).Should().Equal(
            new ActiveWorkerAddress("b", "https://s3worker-b:8080"));
    }
}
