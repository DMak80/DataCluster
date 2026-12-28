using DataCluster.Shared.Core.Docker;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Провижининг-параметры состава (arch/etcdnode/04-placement.md §2) для процессов
/// DataCluster.EtcdNode.Core.Provisioning. AgentEnv — минимальный шаблон env
/// managed-узла (ETCD_ARGS добавляет EtcdNodeSpecBuilder; arch/etcdnode/01-agent.md §3);
/// ImageTag — тег локальных образов ветки для env DC_IMAGE_TAG managed-узла
/// (arch/etcdnode/processes/m-branch-image-tag.md §1).
/// Параметры мутабельны: live-обновление настроек (/settings/**) применяется
/// при следующей операции транспортировки (апплайер снапшота обновляет
/// значения; arch/etcdnode/01-agent.md §3).</summary>
public sealed class EtcdProvisioningOptions(
    string mode, string network, string image, string plainHost,
    int nodeBootSec, int nodeDeadSec, int healthIntervalSec,
    IReadOnlyDictionary<string, string> agentEnv,
    ApiTlsMaterial? apiTlsMaterial = null,
    string imageTag = BranchImageName.DefaultTag)
{
    public string Mode { get; set; } = mode;
    public string Network { get; set; } = network;
    public string Image { get; set; } = image;
    public string ImageTag { get; set; } = imageTag;
    public string PlainHost { get; set; } = plainHost;
    public int NodeBootSec { get; set; } = nodeBootSec;
    public int NodeDeadSec { get; set; } = nodeDeadSec;
    public int HealthIntervalSec { get; set; } = healthIntervalSec;
    public IReadOnlyDictionary<string, string> AgentEnv { get; set; } = agentEnv;

    /// <summary>Эффективный идентификатор установки из
    /// /settings/etcdnode/installationId (4 строчных hex, 16 бит); null —
    /// ключ отсутствует/невалиден, добавление члена fail-closed
    /// (arch/etcdnode/00-etcd-contract.md §5).</summary>
    public ushort? InstallationId { get; set; }

    /// <summary>API TLS-материал (задача 7): инжект в env managed-узла
    /// (EtcdNodeSpecBuilder.Build, 01-agent.md §3) и клиентский серт/доверие
    /// для исходящих вызовов (EtcdNodeNeighborClient). Заполняется из
    /// EtcdNodeOptions.Api.Tls при DI-регистрации и live-обновлении
    /// (EtcdNodeSettingsApplier). Полностью null — материал отсутствует,
    /// Build отклоняет тик (ApiTlsProcess перевыпустит ключ).</summary>
    public ApiTlsMaterial? ApiTlsMaterial { get; set; } = apiTlsMaterial;
}

/// <summary>API TLS-материал лидера для managed/external (arch/etcdnode/01-agent.md §3,
/// 09-api-sections.md §3): серверный серт API + CA контура + внутренний
/// клиентский серт CN etcdnode. Поля string? — пустое/null значение не
/// инжектится в env (PutIf-семантика EtcdNodeSpecBuilder).</summary>
public sealed record ApiTlsMaterial(
    string? ServerCertPem,
    string? ServerKeyPem,
    string? ClientCaPem,
    string? ClientCertPem,
    string? ClientKeyPem);
