namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Провижининг-параметры состава (arch/etcdnode/04-placement.md §2) для процессов
/// DataCluster.EtcdNode.Core.Provisioning. AgentEnv — минимальный шаблон env
/// managed-узла (ETCD_ARGS добавляет EtcdNodeSpecBuilder; arch/etcdnode/01-agent.md §3).
/// Параметры мутабельны: live-обновление настроек (/settings/**) применяется
/// при следующей операции транспортировки (апплайер снапшота обновляет
/// значения; arch/etcdnode/01-agent.md §3).</summary>
public sealed class EtcdProvisioningOptions(
    string mode, string network, string image, string plainHost,
    int nodeBootSec, int nodeDeadSec, int healthIntervalSec,
    IReadOnlyDictionary<string, string> agentEnv)
{
    public string Mode { get; set; } = mode;
    public string Network { get; set; } = network;
    public string Image { get; set; } = image;
    public string PlainHost { get; set; } = plainHost;
    public int NodeBootSec { get; set; } = nodeBootSec;
    public int NodeDeadSec { get; set; } = nodeDeadSec;
    public int HealthIntervalSec { get; set; } = healthIntervalSec;
    public IReadOnlyDictionary<string, string> AgentEnv { get; set; } = agentEnv;
}
