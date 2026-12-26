using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Подключение процесса I к лидерскому тику (arch/etcdnode/08-operability.md §1,
// processes/i-worker-reconcile.md §1/§3): фаза Workers перед Coordination,
// общий бюджет на membership-фазу и процесс I, cancellation-гвард до Coordination.
public class LeaderTickReconcileTests
{
    private static LeaderFacts Facts() => new([], [], []);

    [Fact]
    public async Task LeaderTick_RunsWorkersBeforeCoordination_AndResetsBudget_AndProbesMembershipOp()
    {
        var budget = new WorkerReconcileBudget();
        string? lastStructuralOp = null;
        var order = new List<string>();
        var workersSawConsumed = new List<bool>();

        foreach (var op in new[] { "add", "remove", "promote" })
        {
            lastStructuralOp = op;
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
                    _ =>
                    {
                        order.Add("workers");
                        workersSawConsumed.Add(budget.IsConsumed("etcdnode"));
                        return Task.FromResult(Result.Success());
                    },
                    _ =>
                    {
                        order.Add("coordination");
                        return Task.FromResult(Result.Success());
                    }),
                NullLogger<LeaderTick>.Instance,
                budget: budget,
                structuralOpProbe: () => lastStructuralOp is not null ? "etcdnode" : null);

            var result = await tick.RunAsync(CancellationToken.None);

            result.IsSuccess.Should().BeTrue();
            order.Should().Equal(
                "facts", "membership", "supervisor", "password", "api-tls", "services", "workers", "coordination");
            order.Clear();
        }

        workersSawConsumed.Should().Equal(true, true, true);

        lastStructuralOp = null;
        var nextTick = new LeaderTick(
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
                _ =>
                {
                    order.Add("workers");
                    workersSawConsumed.Add(budget.IsConsumed("etcdnode"));
                    return Task.FromResult(Result.Success());
                },
                _ =>
                {
                    order.Add("coordination");
                    return Task.FromResult(Result.Success());
                }),
            NullLogger<LeaderTick>.Instance,
            budget: budget,
            structuralOpProbe: () => lastStructuralOp is not null ? "etcdnode" : null);

        var nextResult = await nextTick.RunAsync(CancellationToken.None);

        nextResult.IsSuccess.Should().BeTrue();
        order.Should().Equal(
            "facts", "membership", "supervisor", "password", "api-tls", "services", "workers", "coordination");
        workersSawConsumed.Should().Equal(true, true, true, false);
    }

    [Fact]
    public async Task LeaderTick_CancelledInWorkers_DoesNotCallCoordination()
    {
        var coordinationCalled = false;
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ => Task.FromResult(Result<LeaderFacts>.Success(Facts())),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Failed(new OperationCanceledException("workers canceled"))),
                _ =>
                {
                    coordinationCalled = true;
                    return Task.FromResult(Result.Success());
                }),
            NullLogger<LeaderTick>.Instance);

        var act = async () => await tick.RunAsync(CancellationToken.None);

        (await act.Should().ThrowAsync<OperationCanceledException>())
            .Which.Message.Should().Be("workers canceled");
        coordinationCalled.Should().BeFalse();
    }
}
