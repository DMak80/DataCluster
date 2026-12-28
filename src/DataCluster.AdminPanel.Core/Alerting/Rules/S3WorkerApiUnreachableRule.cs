namespace DataCluster.AdminPanel.Core.Alerting.Rules;

/// <summary>
/// worker-api-unreachable (critical, target s3worker): канал 1 успешно ответил, но
/// ACTIVE-адресов s3worker нет; мутации канала 2 отдают 503
/// (arch/adminpanel/processes/q-s3-alerts.md §2).
/// </summary>
public sealed class S3WorkerApiUnreachableRule : IAlertRule
{
    public const string KindName = "worker-api-unreachable";
    public const string S3WorkerTarget = "s3worker";

    public string Kind => KindName;

    public IEnumerable<Alert> Evaluate(EtcdSnapshot snapshot, AlertContext context)
    {
        if (!snapshot.S3WorkerAddressesKnown || snapshot.S3WorkerActiveAddresses.Count != 0)
            yield break;

        yield return new Alert(
            $"{KindName}:{S3WorkerTarget}",
            AlertSeverity.Critical,
            KindName,
            S3WorkerTarget,
            "S3Worker has no ACTIVE addresses: channel 1 succeeded with an empty active list, channel 2 mutations return 503",
            null,
            null,
            "no ACTIVE s3worker addresses were returned by channel 1; failures of channel 1 itself keep the previous addresses",
            AlertRemedy.OperatorRunbook,
            "Проверить воркеры s3worker и канал 1; после восстановления алерт снимается успешным тиком канала 1");
    }
}
