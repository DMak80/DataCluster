namespace DataCluster.AdminPanel.Core;

/// <summary>KV из POST /api/admin-panel/keys: значение уже декодировано из base64.</summary>
public sealed record PanelKey(string Key, string Value, ulong ModRevision = 0, ulong Version = 0);
