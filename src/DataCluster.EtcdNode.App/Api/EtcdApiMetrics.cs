using System.Diagnostics.Metrics;

namespace DataCluster.EtcdNode.App.Api;

// Счётчик операций API: etcdnode_api_operations_total{operation,code} —
// инкремент в map-обработчиках ApiModule (успех и ошибки — один хук в финале).
// Экспозиция — общий /metrics (Task 3, AddAppMetrics).
public sealed class EtcdApiMetrics(Meter meter, string name = "etcdnode_api_operations_total")
{
    private readonly Counter<long> _counter = meter.CreateCounter<long>(name);

    // operation ∈ put-etcd-config | get-config | admin-get-config | admin-put-config | admin-keys | admin-cluster-members | admin-cluster-alarms | admin-cluster-maintenance | admin-get-workers | password | discovery-nodes.
    // операция этапа 3: admin-put-worker-count (PUT /api/admin-panel/workers/{type}/count).
    // операции этапа 4: admin-post-worker-server-cert, admin-get-worker-server-cert
    // (POST/GET /api/admin-panel/workers/{type}/server-cert).
    // операции этапа 5: s3worker-settings, s3worker-settings-read, s3worker-settings-delete, s3worker-heartbeat, s3worker-server-cert.
    public void Track(string operation, int statusCode)
        => _counter.Add(1, new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("code", statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture)));
}
