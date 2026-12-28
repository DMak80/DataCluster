using System.Globalization;

namespace DataCluster.S3Worker.App;

// Счётчики /metrics воркера (arch/s3worker/08-operability.md §4, Task 5):
// s3worker_api_operations_total, s3worker_leader_transitions_total, s3worker_up
// и счётчики цикла реконсиляции s3worker_reconcile_* (тики, ветки, клэймы,
// фазы надзора). Потокобезопасный пассивный наблюдатель; секреты не логируются.
public sealed class WorkerMetrics
{
    private static readonly string[] Branches = ["provision", "deprovision", "supervise", "skip"];
    private static readonly string[] ClaimResults = ["acquired", "renewed", "lost", "error"];
    private static readonly string[] KnownPhases =
    [
        "recreated", "recreate-deferred", "unreachable", "running", "silence",
        "blind", "secrets-deferred", "usage", "usage-warning", "address-recovery",
        "address-recovery-failed",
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
            return sb.ToString();
        }
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
}
