using DataCluster.Shared.Core;
using DataCluster.S3Worker.App;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Active-ветка тика (arch/s3worker/08-operability.md §1):
// эксклюзивная H по заявке ротации, иначе C → D → E → G → F.
// Трёхаргументный конструктор ReconcileLoopActions сохраняется ради этапов 9–10.
public sealed class ReconcileLoopBranchTests
{
    private const string BaseUrl = "https://etcd-seed:8080";
    private const string Worker = "worker-a";

    private static ReconcileLoop CreateLoop(
        SettingsStoreHandler store, ReconcileLoopActions actions, WorkerMetrics metrics)
    {
        var repository = new SettingsRepository(new HttpClient(store), BaseUrl);
        var claims = new ClusterClaims(repository);
        return new ReconcileLoop(repository, claims, Worker, TimeProvider.System,
            NullLogger<ReconcileLoop>.Instance, actions, metrics);
    }

    private static void Seed(SettingsStoreHandler store, bool rotate = false)
    {
        store.Values["/s3worker/claims/demo"] =
            $$"""{"instance":"{{Worker}}","since_unix":{{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}}""";
        store.Values["/s3/clusters/demo/config"] =
            """{"platform":"owns3","nodes":1,"created_unix":1000}""";
        if (rotate)
            store.Values["/s3worker/rotations/demo"] =
                """{"requested_unix":1766200000,"requested_by":"adminpanel"}""";
    }

    [Fact]
    public async Task Branch_RotationIsExclusiveOverC_D_E_G_F()
    {
        var store = new SettingsStoreHandler();
        Seed(store, rotate: true);
        var order = new List<string>();
        var metrics = new WorkerMetrics();
        var actions = new ReconcileLoopActions(
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _, _) => { order.Add("C"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("H"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("D"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("E"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("G"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("F"); return ValueTask.FromResult(Result.Success()); });

        var result = await CreateLoop(store, actions, metrics).TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        order.Should().Equal("H");
        metrics.Render().Should().Contain("s3worker_reconcile_phases_total{phase=\"rotate\"} 1");
    }

    [Fact]
    public async Task Branch_OrderCThenDThenEThenGThenF()
    {
        var store = new SettingsStoreHandler();
        Seed(store);
        var order = new List<string>();
        var actions = new ReconcileLoopActions(
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _, _) => { order.Add("C"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("H"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("D"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("E"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("G"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("F"); return ValueTask.FromResult(Result.Success()); });

        var result = await CreateLoop(store, actions, new WorkerMetrics())
            .TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        order.Should().Equal("C", "D", "E", "G", "F");
    }

    [Fact]
    public async Task Branch_GErrorStopsBeforeF()
    {
        var store = new SettingsStoreHandler();
        Seed(store);
        var order = new List<string>();
        var actions = new ReconcileLoopActions(
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _, _) => { order.Add("C"); return ValueTask.FromResult(Result.Success()); },
            null,
            (_, _) => { order.Add("D"); return ValueTask.FromResult(Result.Success()); },
            (_, _) => { order.Add("E"); return ValueTask.FromResult(Result.Success()); },
            (_, _) =>
            {
                order.Add("G");
                return ValueTask.FromResult(Result.Failed(new ApplicationException("mesh failed")));
            },
            (_, _) => { order.Add("F"); return ValueTask.FromResult(Result.Success()); });
        var metrics = new WorkerMetrics();

        var result = await CreateLoop(store, actions, metrics).TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue("ошибка ветки изолируется тиком");
        order.Should().Equal("C", "D", "E", "G");
        metrics.Render().Should().Contain("s3worker_reconcile_errors_total 1");
    }

    [Fact]
    public async Task Branch_ThreeArgActionsConstructorUnchanged()
    {
        var store = new SettingsStoreHandler();
        Seed(store);
        var order = new List<string>();
        // Конструктор этапов 9–10: ровно 3 обязательных аргумента, без изменений.
        var actions = new ReconcileLoopActions(
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _) => ValueTask.FromResult(Result.Success()),
            (_, _, _) => { order.Add("C"); return ValueTask.FromResult(Result.Success()); });
        actions.Rotate.Should().BeNull();
        actions.AddNode.Should().BeNull();
        actions.RemoveNode.Should().BeNull();
        actions.MeshGovernance.Should().BeNull();
        actions.SyncProbe.Should().BeNull();

        var result = await CreateLoop(store, actions, new WorkerMetrics())
            .TickAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        order.Should().Equal("C");
    }
}
