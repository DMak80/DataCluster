using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Подключение процесса J к лидерскому тику (arch/etcdnode/01-agent.md §4,
// 08-operability.md §1, processes/j-worker-coordination.md §1): координация —
// последняя фаза, её отказ накапливается, потеря лидерства прерывает тик до неё.
public class LeaderTickCoordinationTests
{
    private static LeaderFacts Facts() => new([], [], []);

    [Fact]
    public async Task LeaderTick_CallsCoordinationPhaseLast_AndAccumulatesItsError()
    {
        var order = new List<string>();
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ =>
                {
                    order.Add("facts");
                    return Task.FromResult(Result<LeaderFacts>.Success(Facts()));
                },
                (_, _) =>
                {
                    order.Add("membership");
                    return Task.FromResult(Result.Success());
                },
                (_, _) =>
                {
                    order.Add("supervisor");
                    return Task.FromResult(Result.Success());
                },
                (_, _) =>
                {
                    order.Add("password");
                    return Task.FromResult(Result.Success());
                },
                _ =>
                {
                    order.Add("api-tls");
                    return Task.FromResult(Result.Success());
                },
                _ =>
                {
                    order.Add("services");
                    return Task.FromResult(Result.Success());
                },
                _ => Task.FromResult(Result.Success()),
                _ =>
                {
                    order.Add("coordination");
                    return Task.FromResult(Result.Failed(new ApplicationException("coordination failed")));
                }),
            NullLogger<LeaderTick>.Instance);

        var result = await tick.RunAsync(CancellationToken.None);

        order.Should().Equal(
            "facts", "membership", "supervisor", "password", "api-tls", "services", "coordination");
        result.IsSuccess.Should().BeFalse();
        var aggregate = Assert.IsType<AggregateException>(result.Error);
        aggregate.InnerExceptions.Should().Contain(e => e.Message == "coordination failed");
    }

    [Fact]
    public async Task LeaderTick_CancelledInServices_DoesNotCallCoordination()
    {
        using var cts = new CancellationTokenSource();
        var coordinationCalled = false;
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ => Task.FromResult(Result<LeaderFacts>.Success(Facts())),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success()),
                _ =>
                {
                    cts.Cancel();
                    return Task.FromResult(Result.Success());
                },
                _ => Task.FromResult(Result.Success()),
                _ =>
                {
                    coordinationCalled = true;
                    return Task.FromResult(Result.Success());
                }),
            NullLogger<LeaderTick>.Instance);

        var act = async () => await tick.RunAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        coordinationCalled.Should().BeFalse();
    }
}
