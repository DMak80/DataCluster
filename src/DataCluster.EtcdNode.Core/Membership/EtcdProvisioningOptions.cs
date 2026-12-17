namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Провижининг-параметры состава (arch/etcdnode/04-placement.md §2) для процессов
/// DataCluster.EtcdNode.Core.Provisioning. AgentEnv — полный шаблон env контейнера-лидера
/// (EtcdNodeEnv.RenderAgentEnv), доставляемый managed-узлу с перезаписью
/// идентичности (arch/etcdnode/01-agent.md §3).</summary>
public sealed record EtcdProvisioningOptions(
    string Mode, string Network, string Image, string? AdvertisedHost,
    int PortFrom, int PortTo, string PlainHost,
    int NodeBootSec, int NodeDeadSec, int HealthIntervalSec,
    IReadOnlyDictionary<string, string> AgentEnv);
