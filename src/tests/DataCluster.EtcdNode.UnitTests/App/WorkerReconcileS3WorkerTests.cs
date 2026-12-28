using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.Core.Workers;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Связка Process I с реестром из двух типов и регистрация s3worker в Program.cs
// (arch/etcdnode/11-workers.md §1–§2, processes/i-worker-reconcile.md §1/§3,
// план stage-6 Task 5): по одному действию на тип за тик, несколько типов за тик,
// count=0 до нуля, takeover по свежему факту без локального кэша.
public class WorkerReconcileS3WorkerTests
{
    private sealed class Fact(string type)
    {
        public string Type { get; } = type;
        public int Desired { get; set; }
        public int Actual { get; set; }
    }

    private sealed class FactImplementer(
        Fact fact, WorkerReconcileBudget budget, List<string> calls) : IWorkerImplementer
    {
        public string Type => fact.Type;

        public Task<Result<WorkerReconcileDecision>> CompareDesiredWithFactAsync(CancellationToken ct)
        {
            calls.Add($"{Type}:compare");
            ct.ThrowIfCancellationRequested();
            var state = fact.Actual < fact.Desired
                ? WorkerReconcileState.StartOne
                : fact.Actual > fact.Desired
                    ? WorkerReconcileState.StopOne
                    : WorkerReconcileState.InSync;
            return Task.FromResult(Result<WorkerReconcileDecision>.Success(
                new WorkerReconcileDecision(fact.Desired, fact.Actual, state)));
        }

        // Повторяет контракт реального имплементера: списание — исключительно
        // в StartOneAsync/StopOneAsync; при занятом бюджете действия нет.
        public Task<Result> StartOneAsync(CancellationToken ct)
        {
            calls.Add($"{Type}:start");
            if (!budget.TryConsume(Type))
                return Task.FromResult(Result.Success());
            fact.Actual++;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> StopOneAsync(CancellationToken ct)
        {
            calls.Add($"{Type}:stop");
            if (!budget.TryConsume(Type))
                return Task.FromResult(Result.Success());
            if (fact.Actual > 0)
                fact.Actual--;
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
    public async Task Tick_TwoRegisteredTypes_OneStartPerTypeInOneTick()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnodeFact = new Fact("etcdnode") { Desired = 1, Actual = 0 };
        var s3workerFact = new Fact("s3worker") { Desired = 1, Actual = 0 };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["s3worker"] = new FactImplementer(s3workerFact, budget, calls),
            ["etcdnode"] = new FactImplementer(etcdnodeFact, budget, calls),
        }, budget);

        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        calls.Should().Equal(
            "etcdnode:compare", "etcdnode:start",
            "s3worker:compare", "s3worker:start");
        etcdnodeFact.Actual.Should().Be(1);
        s3workerFact.Actual.Should().Be(1);
        budget.IsConsumed("etcdnode").Should().BeTrue();
        budget.IsConsumed("s3worker").Should().BeTrue();
    }

    [Fact]
    public async Task Tick_S3WorkerCountZero_StopsOnePerTickUntilZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var fact = new Fact("s3worker") { Desired = 0, Actual = 2 };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["s3worker"] = new FactImplementer(fact, budget, calls),
        }, budget);

        for (var tick = 1; tick <= 3; tick++)
        {
            budget.Reset();
            var result = await process.TickAsync(ct);
            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            fact.Actual.Should().Be(2 - (tick <= 2 ? tick : 2));
        }

        calls.Should().Equal(
            "s3worker:compare", "s3worker:stop",
            "s3worker:compare", "s3worker:stop",
            "s3worker:compare");
        fact.Actual.Should().Be(0);
    }

    [Fact]
    public async Task Tick_EtcdnodeBudgetConsumed_OnlyS3WorkerActs()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var etcdnodeFact = new Fact("etcdnode") { Desired = 1, Actual = 0 };
        var s3workerFact = new Fact("s3worker") { Desired = 1, Actual = 0 };
        var process = NewProcess(new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["etcdnode"] = new FactImplementer(etcdnodeFact, budget, calls),
            ["s3worker"] = new FactImplementer(s3workerFact, budget, calls),
        }, budget);

        budget.TryConsume("etcdnode").Should().BeTrue();
        var result = await process.TickAsync(ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        calls.Should().Equal("etcdnode:compare", "s3worker:compare", "s3worker:start");
        etcdnodeFact.Actual.Should().Be(0);
        s3workerFact.Actual.Should().Be(1);
    }

    [Fact]
    public async Task Takeover_NewProcessWithSameBudgetAndFreshFact_FinishesWithoutLocalCache()
    {
        var ct = TestContext.Current.CancellationToken;
        var budget = new WorkerReconcileBudget();
        var calls = new List<string>();
        var fact = new Fact("s3worker") { Desired = 2, Actual = 0 };
        var implementers = new Dictionary<string, IWorkerImplementer>(StringComparer.Ordinal)
        {
            ["s3worker"] = new FactImplementer(fact, budget, calls),
        };
        var first = NewProcess(implementers, budget);

        var firstTick = await first.TickAsync(ct);
        firstTick.IsSuccess.Should().BeTrue(firstTick.Error?.Message);
        fact.Actual.Should().Be(1);

        // Смена лидера: новый процесс с тем же бюджетом и тем же свежим фактом.
        var takeover = NewProcess(implementers, budget);
        var sameTick = await takeover.TickAsync(ct);
        sameTick.IsSuccess.Should().BeTrue(sameTick.Error?.Message);
        fact.Actual.Should().Be(1);

        budget.Reset();
        var nextTick = await takeover.TickAsync(ct);
        nextTick.IsSuccess.Should().BeTrue(nextTick.Error?.Message);
        fact.Actual.Should().Be(2);

        budget.Reset();
        var finalTick = await takeover.TickAsync(ct);
        finalTick.IsSuccess.Should().BeTrue(finalTick.Error?.Message);
        calls.Should().Equal(
            "s3worker:compare", "s3worker:start",
            "s3worker:compare",
            "s3worker:compare", "s3worker:start",
            "s3worker:compare");
    }

    [Fact]
    public void Program_RegistersS3WorkerImplementerInReconcileRegistry()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? programPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "DataCluster.EtcdNode.App", "Program.cs");
            if (File.Exists(candidate))
            {
                programPath = candidate;
                break;
            }

            dir = dir.Parent;
        }

        programPath.Should().NotBeNull("Program.cs должен находиться в корне worktree");
        var source = File.ReadAllText(programPath!);
        source.Should().Contain(
            "[\"s3worker\"] = sp.GetRequiredService<S3WorkerImplementer>()",
            because: "Program.cs:325-329 должен регистрировать имплементер s3worker для ReconcileLoop");
    }
}
