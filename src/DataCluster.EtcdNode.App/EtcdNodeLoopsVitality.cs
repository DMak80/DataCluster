using DataCluster.Shared.Core.Hosting;

namespace DataCluster.EtcdNode.App;

public sealed class EtcdNodeLoopsVitality(EtcdNodeOptionsProvider provider, HealthState health) : ILoopsVitality
{
    public IReadOnlyList<LoopHeartbeat> Snapshot()
    {
        var watchdog = provider.Current.Loops.Watchdog;
        var staleAfter = TimeSpan.FromSeconds(
            Math.Max(1, watchdog.Multiplier) * Math.Max(1, watchdog.CheckIntervalSec));
        var snap = health.Snapshot();
        return
        [
            new LoopHeartbeat("keepalive", snap.LastKeepaliveTick, staleAfter),
            new LoopHeartbeat("reconcile", snap.LastReconcileActivity ?? snap.LastReconcileTick, staleAfter),
        ];
    }
}
