using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.App.Workers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.EtcdNode.UnitTests.Provisioning;
using DataCluster.Shared.Docker;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Лидерский процесс I выравнивания (план stage-3 Task 5, тесты 6–11):
// обход типов по Ordinal, ≤1 действия на тип за тик, несколько типов за тик,
// count=0, DESIRED_UNKNOWN, FAILED и cancellation-гвард
// (arch/etcdnode/processes/i-worker-reconcile.md §1–§5).
public class WorkerReconcileProcessTests
{
    private sealed class RecordingImplementer(
        string type, WorkerReconcileBudget budget, List<string> calls) : IWorkerImplementer
    {
        public string Type { get; } = type;
        public string State { get; set; } = WorkerReconcileState.InSync;
        public int Desired { get; set; } = 1;
        public int Actual { get; set; } = 1;
        public bool FailStart { get; set; }
        public Action? OnCompare { get; set; }

        public Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct)
        {
            calls.Add($"{Type}:compare");
            OnCompare?.Invoke();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(Desired, Actual, State)));
        }

        // Повторяет контракт реального имплементера: списание — исключительно
        // в StartOneAsync/StopOneAsync; при занятом бюджете действия нет.
        public Task<Result> StartOneAsync(CancellationToken ct)
        {
            calls.Add($"{Type}:start");
            if (!budget.TryConsume(Type))
                return Task.FromResult(Result.Success());
            Actual++;
            return Task.FromResult(FailStart
                ? Result.Failed(new ApplicationException("docker daemon refused"))
                : Result.Success());
        }

        public Task<Result> StopOneAsync(CancellationToken ct)
        {
            calls.Add($"{Type}:stop");
            if (!budget.TryConsume(Type))
                return Task.FromResult(Result.Success());
            if (Actual > 0)
                Actual--;
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<WorkerAddressStatusItem>>> GetAddressAndStatusAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<WorkerAddressStatusItem>>.Success(
                (IReadOnlyList<WorkerAddressStatusItem>)[]));
    }

    private static WorkerReconcileProcess NewProcess(
        IReadOnlyDictionary<string, IWorkerImplementer> implementers, WorkerReconcileBudget budget)
        => new(implementers, budget, NullLogger<WorkerReconcileProcess>.Instance);

    [Fact]
    public async Task Tick_OneActionPerTypePerTick_MultipleTypesInOneTick()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnode = new RecordingImplementer("etcdnode", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0,
        };
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0,
        };
        // Реестр заполнен в обратном порядке: обход обязан идти по Ordinal.
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["s3worker"] = s3worker,
            ["etcdnode"] = etcdnode,
        }, budget);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        calls.Should().Equal(
            "etcdnode:compare", "etcdnode:start",
            "s3worker:compare", "s3worker:start");
        budget.IsConsumed("etcdnode").Should().BeTrue();
        budget.IsConsumed("s3worker").Should().BeTrue();

        // Реальная связка WorkerReconcileProcess + EtcdNodeWorkerImplementer на
        // одном синглтоне budget (без фиктивного имплементера etcdnode):
        // ровно одно структурное действие etcdnode за тик.
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(6, 1);
        var linkedBudget = new WorkerReconcileBudget();
        var docker = new SingleActionDocker
        {
            Containers =
            [
                new DockerContainer("c1", ["/c1"], "running", "img",
                    WorkerAttribution.LabelsFor("etcdnode", "i1")),
                new DockerContainer("c2", ["/c2"], "running", "img",
                    WorkerAttribution.LabelsFor("etcdnode", "i2")),
                new DockerContainer("c3", ["/c3"], "running", "img",
                    WorkerAttribution.LabelsFor("etcdnode", "i3")),
            ],
        };
        var store = new WorkerCoordinationStore(gateway);
        var real = new EtcdNodeWorkerImplementer(
            gateway, [EtcdDomainKeys.LocalEndpoint], docker,
            SingleActionRig.NewMembership(gateway), linkedBudget, store,
            () => (30, 90), new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)),
            NullLogger<EtcdNodeWorkerImplementer>.Instance);
        var linked = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = real,
        }, linkedBudget);

        var linkedTick = await linked.TickAsync(ct);

        linkedTick.IsSuccess.Should().BeTrue(linkedTick.Error?.Message);
        gateway.MemberAddCalls.Should().HaveCount(1);
        linkedBudget.IsConsumed("etcdnode").Should().BeTrue();
    }

    [Fact]
    public async Task Tick_BudgetAlreadyConsumedForOneType_SkipsOnlyThatType()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnode = new RecordingImplementer("etcdnode", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0,
        };
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0,
        };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = etcdnode,
            ["s3worker"] = s3worker,
        }, budget);

        budget.TryConsume("etcdnode").Should().BeTrue();
        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        calls.Should().Equal("etcdnode:compare", "s3worker:compare", "s3worker:start");
        s3worker.Actual.Should().Be(1);
        etcdnode.Actual.Should().Be(0);
    }

    [Fact]
    public async Task Tick_CountZero_StopsOnePerTickUntilActualZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.StopOne, Desired = 0, Actual = 3,
        };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["s3worker"] = s3worker,
        }, budget);

        for (var tick = 1; tick <= 3; tick++)
        {
            budget.Reset();
            var result = await process.TickAsync(ct);
            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            s3worker.Actual.Should().Be(3 - tick);
        }

        budget.Reset();
        s3worker.State = s3worker.Actual > s3worker.Desired
            ? WorkerReconcileState.StopOne : WorkerReconcileState.InSync;
        var final = await process.TickAsync(ct);
        final.IsSuccess.Should().BeTrue(final.Error?.Message);
        calls.Should().Equal(
            "s3worker:compare", "s3worker:stop",
            "s3worker:compare", "s3worker:stop",
            "s3worker:compare", "s3worker:stop",
            "s3worker:compare");
        s3worker.Actual.Should().Be(0);
    }

    [Fact]
    public async Task Tick_DesiredUnknown_NoActions()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnode = new RecordingImplementer("etcdnode", budget, calls)
        {
            State = WorkerReconcileState.DesiredUnknown,
        };
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.DesiredUnknown,
        };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = etcdnode,
            ["s3worker"] = s3worker,
        }, budget);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        calls.Should().Equal("etcdnode:compare", "s3worker:compare");
        budget.IsConsumed("etcdnode").Should().BeFalse();
        budget.IsConsumed("s3worker").Should().BeFalse();
    }

    [Fact]
    public async Task Tick_FailedAction_AccumulatesError_DoesNotStopOtherTypes()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnode = new RecordingImplementer("etcdnode", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0, FailStart = true,
        };
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0,
        };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = etcdnode,
            ["s3worker"] = s3worker,
        }, budget);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeFalse();
        calls.Should().Equal(
            "etcdnode:compare", "etcdnode:start",
            "s3worker:compare", "s3worker:start");
        s3worker.Actual.Should().Be(1);
    }

    [Fact]
    public async Task Tick_Cancellation_StopsBeforeNextType()
    {
        using var cts = new CancellationTokenSource();
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnode = new RecordingImplementer("etcdnode", budget, calls)
        {
            State = WorkerReconcileState.StartOne,
            OnCompare = () => cts.Cancel(),
        };
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.StartOne,
        };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = etcdnode,
            ["s3worker"] = s3worker,
        }, budget);

        await Assert.ThrowsAsync<OperationCanceledException>(() => process.TickAsync(cts.Token));
        calls.Should().Equal("etcdnode:compare");
    }

    [Fact]
    public async Task S3WorkerUnaffectedByEtcdnodeRotationBudget()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        for (var k = 1; k <= 3; k++)
            SingleActionRig.SeedRunningManaged(gateway, k, (ulong)(k + 1));
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(1))] =
            $"\"{ManagedNodeStates.Removing}\"";
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(4, 1);

        var budget = new WorkerReconcileBudget();
        // Ротация etcdnode списала общий бюджет типа; s3worker выравнивается независимо
        // (arch/etcdnode/08-operability.md §1, processes/i-worker-reconcile.md §3).
        budget.TryConsume("etcdnode").Should().BeTrue();
        var calls = new List<string>();
        var s3worker = new RecordingImplementer("s3worker", budget, calls)
        {
            State = WorkerReconcileState.StartOne, Desired = 1, Actual = 0,
        };
        var etcdnode = new EtcdNodeWorkerImplementer(
            gateway, [EtcdDomainKeys.LocalEndpoint], new SingleActionDocker(),
            SingleActionRig.NewMembership(gateway), budget,
            new WorkerCoordinationStore(gateway), () => (30, 90),
            new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1000)),
            NullLogger<EtcdNodeWorkerImplementer>.Instance);
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = etcdnode,
            ["s3worker"] = s3worker,
        }, budget);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        calls.Should().Equal("s3worker:compare", "s3worker:start");
        s3worker.Actual.Should().Be(1);
        budget.IsConsumed("s3worker").Should().BeTrue();
        gateway.MemberAddCalls.Should().BeEmpty();
        gateway.MemberRemoveCalls.Should().BeEmpty();
    }
}
