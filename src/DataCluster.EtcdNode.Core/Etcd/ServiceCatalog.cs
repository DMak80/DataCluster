using System.Text.RegularExpressions;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Пара публикации порта управляемого сервиса
/// (arch/etcdnode/processes/e-services.md §3): контейнерный и host-порты.</summary>
public sealed record ServicePort(int Container, int Host);

/// <summary>Валидная декларация сервиса из ветки /settings/services/**
/// (arch/etcdnode/00-etcd-contract.md §6). Модель immutable: снапшот
/// настроек публикует каталог целиком.</summary>
public sealed record ServiceDeclaration(
    string Name,
    string Image,
    int Count,
    IReadOnlyList<ServicePort> Ports,
    IReadOnlyDictionary<string, string> Env,
    bool ApiClient);

/// <summary>Отвергнутая декларация: имя ветки и причина. Невалидная
/// декларация не блокирует остальные (arch/etcdnode/processes/e-services.md §2).</summary>
public sealed record InvalidServiceDeclaration(string Name, string Reason);

/// <summary>Каталог сервисов снапшота: только валидные декларации, отсортированные
/// по имени ordinal; invalid — отдельный список для лога.</summary>
public sealed record ServiceCatalog(
    IReadOnlyList<ServiceDeclaration> Services,
    IReadOnlyList<InvalidServiceDeclaration> Invalid)
{
    public static ServiceCatalog Empty { get; } = new([], []);
}

/// <summary>Парсер полного префикса /settings/services/**: один параметр —
/// один ключ; unknown-ключи игнорируются; правила валидации —
/// arch/etcdnode/processes/e-services.md §2.</summary>
public static class ServiceCatalogParser
{
    private static readonly Regex NameRegex =
        new("^[a-z0-9][a-z0-9-]{0,62}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] ReservedNames =
    [
        "etcd-seed",
        "startup-panel",
        "datacluster-startup-panel",
    ];

    public static ServiceCatalog Parse(SettingsDocument document)
    {
        var services = new List<ServiceDeclaration>();
        var invalid = new List<InvalidServiceDeclaration>();

        foreach (var group in document.Values
                     .Where(p => p.Key.StartsWith(SettingsKeys.ServicesPrefix, StringComparison.Ordinal))
                     .GroupBy(p => ServiceName(p.Key))
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var name = group.Key;
            if (!NameRegex.IsMatch(name))
            {
                invalid.Add(new(name, "invalid service name (expected ^[a-z0-9][a-z0-9-]{0,62}$)"));
                continue;
            }

            if (ReservedNames.Contains(name, StringComparer.Ordinal)
                || name.StartsWith("etcd-node-", StringComparison.Ordinal))
            {
                invalid.Add(new(name, "service name is reserved"));
                continue;
            }

            var error = TryParseService(name, group, out var declaration);
            if (error is not null)
                invalid.Add(new(name, error));
            else if (declaration is not null)
                services.Add(declaration);
        }

        services.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        invalid.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new ServiceCatalog(services, invalid);
    }

    private static string ServiceName(string key)
    {
        var remainder = key[SettingsKeys.ServicesPrefix.Length..];
        var slash = remainder.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? remainder : remainder[..slash];
    }

    private static string? TryParseService(
        string name,
        IEnumerable<KeyValuePair<string, string>> keys,
        out ServiceDeclaration? declaration)
    {
        declaration = null;
        var dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in keys)
            dictionary[key] = value;

        var image = Value(dictionary, name, "image");
        if (string.IsNullOrWhiteSpace(image))
            return "image is required";

        if (Value(dictionary, name, "count") is { } rawCount)
        {
            if (!int.TryParse(rawCount, out var count) || count != 1)
                return $"count must be 1, got '{rawCount}'";
        }

        var ports = new Dictionary<int, (int? Container, int? Host)>();
        var portPrefix = $"{SettingsKeys.ServicesPrefix}{name}/ports/";
        foreach (var key in dictionary.Keys.Where(k => k.StartsWith(portPrefix, StringComparison.Ordinal)))
        {
            var remainder = key[portPrefix.Length..];
            var parts = remainder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2
                || (parts[1] != "container" && parts[1] != "host")
                || !int.TryParse(parts[0], out var portIndex))
            {
                continue; // unknown port key
            }

            var current = ports.TryGetValue(portIndex, out var pair)
                ? pair
                : (Container: (int?)null, Host: (int?)null);
            if (!int.TryParse(dictionary[key], out var port) || port is < 1 or > 65535)
                return $"port '{dictionary[key]}' must be an integer in range 1..65535 ({key})";
            if (parts[1] == "container")
                current.Container = port;
            else
                current.Host = port;
            ports[portIndex] = current;
        }

        var parsedPorts = new List<ServicePort>();
        foreach (var (_, pair) in ports.OrderBy(p => p.Key))
        {
            if (pair.Container is not { } container || pair.Host is not { } host)
                return "port pair is incomplete (both container and host are required)";
            parsedPorts.Add(new ServicePort(container, host));
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var envPrefix = $"{SettingsKeys.ServicesPrefix}{name}/env/";
        foreach (var (key, value) in dictionary.Where(p => p.Key.StartsWith(envPrefix, StringComparison.Ordinal)))
        {
            var envKey = key[envPrefix.Length..];
            if (envKey.Length == 0)
                return "env key must not be empty";
            env[envKey] = value;
        }

        var apiClient = false;
        if (Value(dictionary, name, "api-client") is { } rawApiClient)
        {
            if (rawApiClient != "true" && rawApiClient != "false")
                return $"api-client must be true or false, got '{rawApiClient}'";
            apiClient = rawApiClient == "true";
        }

        declaration = new ServiceDeclaration(
            name, image, 1, parsedPorts, env, apiClient);
        return null;
    }

    private static string? Value(
        IReadOnlyDictionary<string, string> dictionary, string name, string leaf)
    {
        var key = $"{SettingsKeys.ServicesPrefix}{name}/{leaf}";
        return dictionary.TryGetValue(key, out var value) ? value : null;
    }
}
