namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Состояния выравнивания воркера (arch/etcdnode/processes/enums.md §11).</summary>
public static class WorkerReconcileState
{
    public const string DesiredUnknown = "DESIRED_UNKNOWN";
    public const string InSync = "IN_SYNC";
    public const string StartOne = "START_ONE";
    public const string StopOne = "STOP_ONE";
    public const string Failed = "FAILED";
}
