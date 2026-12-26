using System.Globalization;

namespace DataCluster.S3Worker.App;

// Счётчики /metrics воркера (arch/s3worker/08-operability.md §4, Task 4):
// s3worker_api_operations_total{result="ok|error"}, s3worker_leader_transitions_total
// и s3worker_up. Потокобезопасный пассивный наблюдатель; в текст метрик секреты не попадают.
public sealed class WorkerMetrics
{
    private readonly object _sync = new();
    private long _apiOperationsOk;
    private long _apiOperationsError;
    private long _leaderTransitions;

    public long ApiOperationsOkTotal { get { lock (_sync) return _apiOperationsOk; } }
    public long ApiOperationsErrorTotal { get { lock (_sync) return _apiOperationsError; } }
    public long LeaderTransitionsTotal { get { lock (_sync) return _leaderTransitions; } }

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

    public string Render()
    {
        lock (_sync)
        {
            return "# TYPE s3worker_up gauge\n"
                 + "s3worker_up 1\n"
                 + "# TYPE s3worker_api_operations_total counter\n"
                 + $"s3worker_api_operations_total{{result=\"ok\"}} "
                 + $"{_apiOperationsOk.ToString(CultureInfo.InvariantCulture)}\n"
                 + $"s3worker_api_operations_total{{result=\"error\"}} "
                 + $"{_apiOperationsError.ToString(CultureInfo.InvariantCulture)}\n"
                 + "# TYPE s3worker_leader_transitions_total counter\n"
                 + $"s3worker_leader_transitions_total {_leaderTransitions.ToString(CultureInfo.InvariantCulture)}\n";
        }
    }
}
