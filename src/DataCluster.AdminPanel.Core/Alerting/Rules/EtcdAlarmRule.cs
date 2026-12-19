using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>etcd-alarm (critical): активные тревоги /v3/maintenance/alarm.</summary>
public sealed class EtcdAlarmRule : IAlertRule
{
    public const string KindName = "etcd-alarm";

    public string Kind => KindName;

    public static string AlarmTypeName(EtcdAlarmType type)
        => type switch
        {
            EtcdAlarmType.NoSpace => "nospace",
            EtcdAlarmType.Corrupt => "corrupt",
            _ => "unknown",
        };

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        foreach (var alarm in snapshot.EtcdStatus.Alarms)
        {
            var type = AlarmTypeName(alarm.Type);
            yield return new Alert(
                $"{KindName}:{alarm.MemberId}:{type}",
                AlertSeverity.Critical,
                KindName,
                $"{alarm.MemberId}:{type}",
                $"etcd alarm {type.ToUpperInvariant()} on member {alarm.MemberId}",
                new Dictionary<string, string>
                {
                    ["memberId"] = alarm.MemberId.ToString(),
                    ["alarmType"] = type,
                },
                null,
                "active etcd alarm (NOSPACE/CORRUPT): the storage cluster is unhealthy; the alarm must be disarmed after the cause is resolved",
                AlertRemedy.OperatorRunbook,
                "inspect etcd members and disk space (etcdctl alarm list; alarm disarm — only after the cause is resolved)");
        }
    }
}
