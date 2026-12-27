using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.App.Loops;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DataCluster.EtcdNode.UnitTests.App;

// Регистрация отложенного старта трёх циклов managed-узла
// (arch/etcdnode/01-agent.md §4, arch/etcdnode/08-operability.md §1):
// TryAddEnumerable дедуплицирует по ImplementationType, поэтому три обёртки
// обязаны иметь три разных типа реализации, иначе стартует только первый цикл.
public class ManagedDeferredLoopsRegistrationTests
{
    [Fact]
    public void ManagedDeferredLoops_RegistersThreeDistinctHostedServices()
    {
        var services = new ServiceCollection();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Program.AddManagedDeferredLoops(services, ready.Task);
        // Повторный вызов не должен схлопнуть регистрации (TryAddEnumerable).
        Program.AddManagedDeferredLoops(services, ready.Task);

        var hosted = services.Where(d => d.ServiceType == typeof(IHostedService)).ToList();
        hosted.Should().HaveCount(3);
        // Generic-перегрузка AddHostedService<T> создаёт factory-дескриптор:
        // TryAddEnumerable берёт тип реализации из Func<IServiceProvider, T>,
        // поэтому три разных T дают три разные регистрации.
        hosted.Select(d => d.ImplementationType ?? d.ImplementationFactory?.Method.ReturnType)
            .Should().Equal(
                typeof(DeferredHostedService<KeepaliveLoop>),
                typeof(DeferredHostedService<ReconcileLoop>),
                typeof(DeferredHostedService<SnapshotLoop>));
        hosted.Should().OnlyContain(d => d.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public async Task DeferredHostedService_GenericWrapper_GatesThreeLoopsUntilReady()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loops = new[] { new FakeLoop(), new FakeLoop(), new FakeLoop() };
        var wrappers = new IHostedService[]
        {
            new DeferredHostedService<FakeLoop>(ready.Task, () => loops[0]),
            new DeferredHostedService<FakeLoop>(ready.Task, () => loops[1]),
            new DeferredHostedService<FakeLoop>(ready.Task, () => loops[2]),
        };

        foreach (var wrapper in wrappers)
            await wrapper.StartAsync(CancellationToken.None);
        loops.Should().OnlyContain(l => !l.Started, "loops must not start before the managed cert gate opens");

        ready.SetResult();
        await WaitUntilAsync(() => loops.All(l => l.Started), TimeSpan.FromSeconds(5),
            "all three deferred loops started after the gate opened");

        foreach (var wrapper in wrappers)
            await wrapper.StopAsync(CancellationToken.None);
        loops.Should().OnlyContain(l => l.Stopped, "all three loops must be stopped with the host");
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan budget, string because)
    {
        var deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate()) return;
            await Task.Delay(25);
        }

        throw new TimeoutException($"condition was not met within {budget.TotalSeconds} s: {because}");
    }

    private sealed class FakeLoop : IHostedService
    {
        public bool Started { get; private set; }
        public bool Stopped { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Stopped = true;
            return Task.CompletedTask;
        }
    }
}
