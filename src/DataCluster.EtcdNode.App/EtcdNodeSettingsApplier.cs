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

        // Каталог сервисов входит в атомарно публикуемый снапшот
        // (arch/etcdnode/processes/e-services.md §1): невалидная декларация
        // логируется и пропускается, но не отвергает базовые настройки.
        var services = ServiceCatalogParser.Parse(doc);
        foreach (var broken in services.Invalid)
            logger.LogWarning(
                "service declaration skipped: service={Name} reason={Reason}", broken.Name, broken.Reason);
        candidate.Services = services;
        provider.Set(candidate);

        // Docker-транспорт/провижининг — при следующей операции: параметры
        // состава обновляются из снапшота (MembershipProcess/NodeSupervisor
        // читают их на тике/операции).
        ApplyProvisioning(candidate, provisioning);
        return true;
    }

    /// <summary>Публикация конфигурации, перечитанной ПОСЛЕ auth (Program.cs,
    /// g §1: managed/external стартуют на env-фоллбеке, /settings/** читается
    /// аутентифицированным gateway по завершении EtcdAuthProcess). Набор уже
    /// провалидирован EtcdNodeEnv.LoadAsync (EnsureValid + watchdog guard);
    /// здесь — S3 CA, снапшот провайдера и провижининг (Docker-топология
    /// managed-узла приходит только из /settings/**, поэтому без обновления
    /// провижининга лидер/надзор работали бы на пустом env-фоллбеке).</summary>
    public void ApplyReloaded(EtcdNodeOptions candidate)
    {
        ApplyS3Ca(candidate);
        provider.Set(candidate);
        ApplyProvisioning(candidate, provisioning);
    }

    // Docker-транспорт/провижининг — при следующей операции: параметры
    // состава обновляются из снапшота (MembershipProcess/NodeSupervisor
    // читают их на тике/операции).
    private static void ApplyProvisioning(EtcdNodeOptions candidate, EtcdProvisioningOptions provisioning)
    {
        provisioning.Mode = candidate.Docker.Mode;
        provisioning.Network = candidate.Docker.Network;
        provisioning.Image = candidate.Docker.Images.EtcdNode;
        provisioning.ImageTag = candidate.ImageTag;
        provisioning.PlainHost = candidate.Docker.Hosts.Length > 0 ? candidate.Docker.Hosts[0].Name : provisioning.PlainHost;
        provisioning.NodeBootSec = candidate.Thresholds.NodeBootSec;
        provisioning.NodeDeadSec = candidate.Thresholds.NodeDeadSec;
        provisioning.HealthIntervalSec = candidate.Thresholds.HealthIntervalSec;
        provisioning.AgentEnv = EtcdNodeEnv.RenderAgentEnv(candidate);
        // Installation ID: невалидное значение не применяется (fail-closed
        // для MembershipProcess.AddAsync, 00-etcd-contract.md §5).
        provisioning.InstallationId = candidate.InstallationId;
        // API TLS-материал (задача 7): live-обновление до инжекта в env новых
        // managed-узлов + клиентского серта/доверия исходящих вызовов.
        provisioning.ApiTlsMaterial = new ApiTlsMaterial(
            candidate.Api.Tls.ServerCertPem, candidate.Api.Tls.ServerKeyPem,
            candidate.Api.Tls.ClientCaPem, candidate.Api.Tls.ClientCertPem,
            candidate.Api.Tls.ClientKeyPem);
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
