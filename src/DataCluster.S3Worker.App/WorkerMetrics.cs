using System.Globalization;

namespace DataCluster.S3Worker.App;

// Счётчики /metrics воркера (arch/s3worker/08-operability.md §4, Tasks 5 и 7):
// s3worker_api_operations_total, s3worker_leader_transitions_total, s3worker_up,
// счётчики цикла реконсиляции s3worker_reconcile_* (тики, ветки, клэймы, фазы),
// а также mesh_* и sync_probe_*. Потокобезопасный пассивный наблюдатель;
// секреты не логируются.
public sealed class WorkerMetrics
{
    private static readonly string[] Branches = ["provision", "deprovision", "supervise", "skip"];
    private static readonly string[] ClaimResults = ["acquired", "renewed", "lost", "error"];
    private static readonly string[] KnownPhases =
    [
        "recreated", "recreate-deferred", "unreachable", "running", "silence",
        "blind", "secrets-deferred", "usage", "usage-warning", "address-recovery",
        "address-recovery-failed", "rotate",
    ];
    private static readonly string[] MeshResults = ["accepted", "conflict", "cleaned"];
    private static readonly string[] SyncProbeResults =
    [
        "runs-ok", "runs-failed", "links-ok", "links-offline",
        "pairs-synced", "pairs-lagging", "pairs-diverged",
    ];

    private readonly object _sync = new();
    private long _apiOperationsOk;
    private long _apiOperationsError;
    private long _leaderTransitions;
    private long _ticksOk;
    private long _ticksError;
    private long _reconcileErrors;
    private readonly Dictionary<string, long> _branches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _claims = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _phases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _mesh = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _syncProbe = new(StringComparer.Ordinal);

    public long ApiOperationsOkTotal { get { lock (_sync) return _apiOperationsOk; } }
    public long ApiOperationsErrorTotal { get { lock (_sync) return _apiOperationsError; } }
    public long LeaderTransitionsTotal { get { lock (_sync) return _leaderTransitions; } }

    public IReadOnlyDictionary<string, long> Phases
    {
        get { lock (_sync) return new Dictionary<string, long>(_phases, StringComparer.Ordinal); }
    }

    public void ApiOperation(bool ok = true)
    {
        lock (_sync)
        {
            if (ok)
                _apiOperationsOk++;
            else
                _apiOperationsError++;
        }
    }

    public void LeaderTransition()
    {
        lock (_sync)
            _leaderTransitions++;
    }

    public void ReconcileTick(bool ok)
    {
        lock (_sync)
        {
            if (ok)
                _ticksOk++;
            else
                _ticksError++;
        }
    }

    public void ReconcileError()
    {
        lock (_sync)
            _reconcileErrors++;
    }

    public void ReconcileBranch(string branch)
    {
        if (!Branches.Contains(branch, StringComparer.Ordinal))
            return;
        lock (_sync)
            _branches[branch] = _branches.GetValueOrDefault(branch) + 1;
    }

    public void ReconcileClaim(string result)
    {
        if (!ClaimResults.Contains(result, StringComparer.Ordinal))
            return;
        lock (_sync)
            _claims[result] = _claims.GetValueOrDefault(result) + 1;
    }

    public void ReconcilePhases(IReadOnlyDictionary<string, long> counts)
    {
        lock (_sync)
        {
            foreach (var (phase, count) in counts)
            {
                if (KnownPhases.Contains(phase, StringComparer.Ordinal) && count > 0)
                    _phases[phase] = _phases.GetValueOrDefault(phase) + count;
            }
        }
    }

    public void ReconcilePhase(string phase)
        => ReconcilePhases(new Dictionary<string, long>(StringComparer.Ordinal) { [phase] = 1 });

    public void MeshOperation(string result)
    {
        if (!MeshResults.Contains(result, StringComparer.Ordinal))
            return;
        lock (_sync)
            _mesh[result] = _mesh.GetValueOrDefault(result) + 1;
    }

    public void MeshOperations(IReadOnlyDictionary<string, long> counts)
    {
        lock (_sync)
        {
            foreach (var (result, count) in counts)
            {
                if (MeshResults.Contains(result, StringComparer.Ordinal) && count > 0)
                    _mesh[result] = Math.Max(_mesh.GetValueOrDefault(result), count);
            }
        }
    }

    public void SyncProbe(string result)
    {
        if (!SyncProbeResults.Contains(result, StringComparer.Ordinal))
            return;
        lock (_sync)
            _syncProbe[result] = _syncProbe.GetValueOrDefault(result) + 1;
    }

    public void SyncProbeOperations(IReadOnlyDictionary<string, long> counts)
    {
        lock (_sync)
        {
            foreach (var (result, count) in counts)
            {
                if (SyncProbeResults.Contains(result, StringComparer.Ordinal) && count > 0)
                    _syncProbe[result] = Math.Max(_syncProbe.GetValueOrDefault(result), count);
            }
        }
    }

    public string Render()
    {
        lock (_sync)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("# TYPE s3worker_up gauge\n")
              .Append("s3worker_up 1\n")
              .Append("# TYPE s3worker_api_operations_total counter\n")
              .Append("s3worker_api_operations_total{result=\"ok\"} ")
              .Append(N(_apiOperationsOk)).Append('\n')
              .Append("s3worker_api_operations_total{result=\"error\"} ")
              .Append(N(_apiOperationsError)).Append('\n')
              .Append("# TYPE s3worker_leader_transitions_total counter\n")
              .Append("s3worker_leader_transitions_total ").Append(N(_leaderTransitions)).Append('\n')
              .Append("# TYPE s3worker_reconcile_ticks_total counter\n")
              .Append("s3worker_reconcile_ticks_total{result=\"ok\"} ").Append(N(_ticksOk)).Append('\n')
              .Append("s3worker_reconcile_ticks_total{result=\"error\"} ").Append(N(_ticksError)).Append('\n')
              .Append("s3worker_reconcile_errors_total ").Append(N(_reconcileErrors)).Append('\n')
              .Append("# TYPE s3worker_reconcile_branches_total counter\n");
            foreach (var branch in Branches)
                sb.Append("s3worker_reconcile_branches_total{branch=\"").Append(branch)
                  .Append("\"} ").Append(N(_branches.GetValueOrDefault(branch))).Append('\n');
            sb.Append("# TYPE s3worker_reconcile_claims_total counter\n");
            foreach (var result in ClaimResults)
                sb.Append("s3worker_reconcile_claims_total{result=\"").Append(result)
                  .Append("\"} ").Append(N(_claims.GetValueOrDefault(result))).Append('\n');
            sb.Append("# TYPE s3worker_reconcile_phases_total counter\n");
            foreach (var phase in KnownPhases)
                sb.Append("s3worker_reconcile_phases_total{phase=\"").Append(phase)
                  .Append("\"} ").Append(N(_phases.GetValueOrDefault(phase))).Append('\n');
            sb.Append("# TYPE s3worker_mesh_operations_total counter\n");
            foreach (var result in MeshResults)
                sb.Append("s3worker_mesh_operations_total{result=\"").Append(result)
                  .Append("\"} ").Append(N(_mesh.GetValueOrDefault(result))).Append('\n');
            sb.Append("# TYPE s3worker_sync_probe_total counter\n");
            foreach (var result in SyncProbeResults)
                sb.Append("s3worker_sync_probe_total{result=\"").Append(result)
                  .Append("\"} ").Append(N(_syncProbe.GetValueOrDefault(result))).Append('\n');
            return sb.ToString();
        }
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
}
