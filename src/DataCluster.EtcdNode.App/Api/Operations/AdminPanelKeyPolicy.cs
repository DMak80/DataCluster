namespace DataCluster.EtcdNode.App.Api.Operations;

/// <summary>Список разрешённых префиксов чтения ключей панелью
/// (arch/etcdnode/09-api-sections.md §5): на этапе 1 разрешены все ключи
/// (любой валидный префикс с ведущим '/'), сужение — roadmap t06.
/// Redaction от списка не зависит.</summary>
public sealed class AdminPanelKeyPolicy
{
    // Один корневой префикс "/" покрывает любой валидный ключ etcd.
    public static AdminPanelKeyPolicy AllowAll { get; } = new(["/"]);

    private readonly IReadOnlyList<string> _allowedPrefixes;

    public AdminPanelKeyPolicy(IReadOnlyList<string> allowedPrefixes)
        => _allowedPrefixes = allowedPrefixes;

    public bool IsAllowed(string prefix)
        => _allowedPrefixes.Any(allowed => prefix.StartsWith(allowed, StringComparison.Ordinal));
}
