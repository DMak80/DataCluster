using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Снапшот префикса /settings/** (arch/etcdnode/00-etcd-contract.md §5):
/// разбор Range-ответа в словарь ключ→значение. Толерантный парсинг:
/// неизвестные ключи префикса игнорируются; битое число ведёт себя как
/// отсутствующий ключ (env-фоллбек/дефолт) — семантика env
/// (arch/etcdnode/01-agent.md §3).</summary>
public sealed class SettingsDocument
{
    private readonly IReadOnlyDictionary<string, string> _values;

    public static readonly SettingsDocument Empty = new(new Dictionary<string, string>());

    public SettingsDocument(IReadOnlyDictionary<string, string> values) => _values = values;

    /// <summary>Range-ответ → документ: только ключи префикса /settings/
    /// (чужие ключи etcd в снапшот не попадают).</summary>
    public static SettingsDocument From(IReadOnlyList<Kv> kvs)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in kvs)
            if (kv.Key.StartsWith(SettingsKeys.Prefix, StringComparison.Ordinal))
                values[kv.Key] = kv.Value;
        return new SettingsDocument(values);
    }

    /// <summary>Все значения документа (ключ → строка).</summary>
    public IReadOnlyDictionary<string, string> Values => _values;

    public bool HasKey(string key) => _values.ContainsKey(key);

    public string? GetString(string key)
        => _values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

    public int? GetInt(string key)
        => GetString(key) is { } raw && int.TryParse(raw, out var v) ? v : null;

    public bool? GetBool(string key)
        => GetString(key) is { } raw && bool.TryParse(raw, out var v) ? v : null;
}
