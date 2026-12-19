namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>worker-unhealthy (warning): живой lease-ключ, но /healthz ≠ 200.</summary>
public sealed class WorkerUnhealthyRule : IAlertRule
{
    public const string KindName = "worker-unhealthy";

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        var live = snapshot.WorkerEndpoints.Select(e => e.InstanceId).ToHashSet(StringComparer.Ordinal);
        foreach (var w in snapshot.WorkerHealth.Where(w =>
                     live.Contains(w.InstanceId) && w.Status != WorkerHealthStatus.Healthy))
        {
            var what = w.Status == WorkerHealthStatus.Degraded
                ? $"/healthz returned non-200 ({w.Detail ?? "degraded"})"
                : $"unreachable at the lease-key URL ({w.Detail ?? "network error"})";
            yield return new Alert(
                $"{KindName}:etcdnode/{w.InstanceId}",
                AlertSeverity.Warning,
                KindName,
                "etcdnode",
                $"EtcdNode instance {w.InstanceId} is unhealthy: {what}",
                new Dictionary<string, string>
                {
                    ["instance"] = w.InstanceId,
                    ["url"] = w.Url,
                    ["checked_unix"] = w.CheckedAtUtc.ToUnixTimeSeconds().ToString(),
                },
                null,
                "lease key is alive but the process health probe is failing: /healthz sections are degraded; the docker healthcheck will stop the container next",
                AlertRemedy.OperatorRunbook,
                "check docker logs of the agent container and /healthz directly; restore the dependency (etcd/docker) or restart the container");
        }
    }
}
