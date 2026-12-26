namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Три канонические метки атрибуции контейнеров и томов, own-only,
/// и распознавание legacy-метки существующих managed-узлов
/// (arch/etcdnode/11-workers.md §3).</summary>
public static class WorkerAttribution
{
    public const string ManagedKey = "datacluster.managed";
    public const string TypeKey = "datacluster.worker.type";
    public const string InstanceKey = "datacluster.worker.instance";
    public const string LegacyEtcdNodeKey = "etcdnode";
    public const string LegacyEtcdNodeValue = "member";

    public static IReadOnlyDictionary<string, string> LabelsFor(string type, string instance)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ManagedKey] = "true",
            [TypeKey] = type,
            [InstanceKey] = instance,
        };

        if (string.Equals(type, "etcdnode", StringComparison.Ordinal))
            labels[LegacyEtcdNodeKey] = LegacyEtcdNodeValue;

        return labels;
    }

    public static bool IsAttributed(
        IReadOnlyDictionary<string, string>? labels, string type, string? instance = null)
        => labels is not null
           && labels.TryGetValue(ManagedKey, out var managed) && managed == "true"
           && labels.TryGetValue(TypeKey, out var labelType) && labelType == type
           && (instance is null
               || (labels.TryGetValue(InstanceKey, out var labelInstance) && labelInstance == instance));

    public static bool IsLegacyEtcdNode(IReadOnlyDictionary<string, string>? labels)
        => labels is not null
           && labels.TryGetValue(LegacyEtcdNodeKey, out var value)
           && value == LegacyEtcdNodeValue;
}
