using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Api;

/// <summary>Результат чтения ключей: декодированные значения и штатные ошибки разбора.</summary>
public sealed record KeysReadResult(IReadOnlyList<PanelKey> Items, IReadOnlyList<KeyParseError> Errors);

/// <summary>Член etcd из GET /api/admin-panel/cluster/maintenance.</summary>
public sealed record MaintenanceMember(
    ulong Id,
    string Endpoint,
    bool Reachable,
    string Version,
    long DbSizeBytes,
    bool Leader,
    ulong RaftTerm,
    IReadOnlyList<string> Errors);
