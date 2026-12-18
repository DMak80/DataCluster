using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core.Hosting;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App;

/// <summary>Применение снапшота /settings/** к живому агенту
/// (arch/etcdnode/01-agent.md §3): полный набор валидируется fail-fast
/// инвариантами (SettingsValidation/EtcdNodeStartupChecks + watchdog-гард);
/// невалидный набор НЕ применяется — прежние значения сохраняются, факт
/// отказа в лог. Пороги/циклы/слепки применяются сразу (циклы читают
/// провайдер), docker-транспорт/провижининг — при следующей операции.</summary>
public sealed class EtcdNodeSettingsApplier(
    EtcdNodeOptionsProvider provider,
    EtcdProvisioningOptions provisioning,
    ILogger<EtcdNodeSettingsApplier> logger)
{
    /// <summary>apply-делегат поллера: true — набор принят и применён.</summary>
    public bool Apply(SettingsDocument doc)
    {
        var candidate = EtcdNodeEnv.Merge(doc, provider.Current);
        try
        {
            EtcdNodeStartupChecks.EnsureValid(candidate);
            ApplyS3Ca(candidate);
        }
        catch (Exception e)
        {
            logger.LogWarning("settings update rejected (invalid set): {Message}", e.Message);
            return false;
        }

        if (!EtcdNodeStartupChecks.WatchdogGuard(candidate))
        {
            logger.LogWarning(
                "settings update rejected: watchdog guard (scan/keepalive {Slowest} s must be below teardown threshold)",
                Math.Max(candidate.Loops.ScanIntervalSec, candidate.Loops.KeepaliveSec));
            return false;
        }

        provider.Set(candidate);

        // Docker-транспорт/провижининг — при следующей операции: параметры
        // состава обновляются из снапшота (MembershipProcess/NodeSupervisor
        // читают их на тике/операции).
        provisioning.Mode = candidate.Docker.Mode;
        provisioning.Network = candidate.Docker.Network;
        provisioning.Image = candidate.Docker.Images.EtcdNode;
        provisioning.PlainHost = candidate.Docker.Hosts.Length > 0 ? candidate.Docker.Hosts[0].Name : provisioning.PlainHost;
        provisioning.NodeBootSec = candidate.Thresholds.NodeBootSec;
        provisioning.NodeDeadSec = candidate.Thresholds.NodeDeadSec;
        provisioning.HealthIntervalSec = candidate.Thresholds.HealthIntervalSec;
        provisioning.AgentEnv = EtcdNodeEnv.RenderAgentEnv(candidate);
        return true;
    }

    // S3 CA: live-обновление доходит до экспортёра слепков (02-snapshots §1/§3):
    // PEM перезаписывается в файл, путь обновляется; битый PEM — исключение
    // (набор отвергается, прежний файл/путь сохраняются).
    private static void ApplyS3Ca(EtcdNodeOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.S3CaPem))
        {
            o.S3CaPemPath = null;
            return;
        }

        var path = Path.Combine(Path.GetTempPath(), "etcdnode-s3-ca.pem");
        File.WriteAllText(path, o.S3CaPem);
        DataCluster.Shared.Tls.TlsMaterial.LoadPem(o.S3CaPem);
        o.S3CaPemPath = path;
    }
}
