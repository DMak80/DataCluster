using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.Etcd.Parsing;

/// <summary>Сервисы контура, которым нужен клиентский серт API (api-client=true).</summary>
public sealed record ServicesParseResult(
    IReadOnlyList<string> ApiClientServices,
    IReadOnlyList<KeyParseError> Errors);

/// <summary>
/// Парсер /settings/services/**: панель читает только имена сервисов и флаг
/// api-client (строковое значение "true"). Неизвестные ключи и прочие поля
/// декларации игнорируются; битый флаг — parseError, тик не роняет.
/// </summary>
public static class ServicesParser
{
    public static ServicesParseResult Parse(IReadOnlyList<Kv> kvs)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var errors = new List<KeyParseError>();
        foreach (var kv in kvs)
        {
            var segments = kv.Key.Split('/');
            if (segments.Length != 5 || segments[1] != "settings" || segments[2] != "services")
                continue;
            if (segments[3].Length == 0 || segments[4] != "api-client")
                continue;

            var value = kv.Value.Trim().Trim('"');
            switch (value)
            {
                case "true":
                    names.Add(segments[3]);
                    break;
                case "false":
                    break;
                default:
                    errors.Add(new(kv.Key, $"api-client must be true|false, got: {value}"));
                    break;
            }
        }

        return new([.. names], errors);
    }
}
