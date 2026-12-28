using System.Globalization;
using System.Text.RegularExpressions;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Валидация заявок и толерантный разбор ключей домена
// (arch/s3worker/07-api.md §3, arch/s3-clusters/02-keys.md §1–§3).
public static partial class DomainValidation
{
    public const string PlatformOwnS3 = "owns3";
    public const int MaxInstances = 9;
    public const decimal MinCpuCores = 0.01m;
    public const decimal MaxCpuCores = 64m;
    public const ulong MinGiB = 1;
    public const ulong MaxGiB = 65536;

    // \z вместо $: в .NET $ совпадает и перед завершающим \n, что пропустило бы имя «demo\n».
    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex NameRegex();

    [GeneratedRegex("^([1-9][0-9]*)Gi\\z", RegexOptions.CultureInvariant)]
    private static partial Regex GiBRegex();

    public static bool IsValidName(string? name)
        => name is not null && NameRegex().IsMatch(name);

    public static bool IsActive(ClusterConfig? config) => config is not null && config.State is null;

    // Селектор — непустая конъюнкция допустимых атрибутов хоста
    // (arch/s3-clusters/04-placement.md §1–§2). Неизвестные поля JSON игнорируются.
    public static bool IsValidPlacement(PlacementSelector? selector)
    {
        if (selector is null)
            return false;
        if (selector.DockerHost is not null && !HasText(selector.DockerHost))
            return false;
        if (selector.SwarmNode is not null && !HasText(selector.SwarmNode))
            return false;
        if (selector.SwarmLabels is not null
            && (selector.SwarmLabels.Count == 0
                || selector.SwarmLabels.Any(pair => !HasText(pair.Key) || !HasText(pair.Value))))
            return false;

        return HasText(selector.DockerHost)
            || HasText(selector.SwarmNode)
            || selector.SwarmLabels is { Count: > 0 };
    }

    // cpu — десятичные ядра 0.01..64; mem/disk — целые 1..65536 GiB в формате "<n>Gi".
    public static bool IsValidResources(NodeResources? resources)
        => resources is not null
           && decimal.TryParse(resources.Cpu, NumberStyles.AllowDecimalPoint,
               CultureInfo.InvariantCulture, out var cpu)
           && cpu >= MinCpuCores && cpu <= MaxCpuCores
           && IsValidGiB(resources.Mem)
           && IsValidGiB(resources.Disk);

    public static bool IsValidGiB(string? value)
        => value is not null
           && GiBRegex().IsMatch(value)
           && ulong.TryParse(value[..^2], NumberStyles.None, CultureInfo.InvariantCulture, out var gib)
           && gib >= MinGiB && gib <= MaxGiB;

    public static Result<ClusterConfig> TryParseConfig(string value)
        => DomainJson.TryParse<ClusterConfig>(value);

    public static Result<PlacementSelector> TryParsePlacement(string value)
        => DomainJson.TryParse<PlacementSelector>(value);

    public static Result<NodeResources> TryParseResources(string value)
        => DomainJson.TryParse<NodeResources>(value);

    public static Result<NodeUsage> TryParseUsage(string value)
        => DomainJson.TryParse<NodeUsage>(value);

    public static Result<ClusterSecrets> TryParseSecrets(string value)
        => DomainJson.TryParse<ClusterSecrets>(value);

    public static Result<IReadOnlyDictionary<string, PortAllocRecord>> TryParsePortAlloc(string value)
        => DomainJson.TryParse<IReadOnlyDictionary<string, PortAllocRecord>>(value);

    public static Result<WorkJournalRecord> TryParseWorkJournal(string value)
        => DomainJson.TryParse<WorkJournalRecord>(value);

    public static Result<string> TryParseString(string value)
        => DomainJson.TryParse<string>(value);

    // Заявка создания: 200 при успехе, 400 / 409 / 422 при отказе
    // (arch/s3worker/07-api.md §1, §3). existingConfigItems — прочитанные
    // каналом 3 ключи /s3/clusters/<C>/config с Version и ModRevision.
    public static Result<CreateClusterRequest> ValidateCreate(
        CreateClusterRequest request,
        IReadOnlyDictionary<string, SettingsReadItem> existingConfigItems,
        (string AccessKey, string SecretKey) specialPair,
        out int statusCode)
    {
        statusCode = 400;
        if (request is null)
            return Result<CreateClusterRequest>.Failed(new ApplicationException("create request is null"));

        if (!IsValidName(request.Name)
            || !string.Equals(request.Platform, PlatformOwnS3, StringComparison.Ordinal))
            return Result<CreateClusterRequest>.Failed(new ApplicationException("invalid cluster name or platform"));

        var instances = request.Instances ?? [];
        if (instances.Count > MaxInstances)
            return Result<CreateClusterRequest>.Failed(new ApplicationException("too many instances"));

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            if (instance is null || !IsValidName(instance.Name) || !names.Add(instance.Name))
                return Result<CreateClusterRequest>.Failed(new ApplicationException("invalid or duplicate instance name"));
            if (!IsValidPlacement(instance.Placement) || !IsValidResources(instance.Resources))
                return Result<CreateClusterRequest>.Failed(new ApplicationException("invalid placement or resources"));
        }

        var ownConfigKey = $"/s3/clusters/{request.Name}/config";
        foreach (var (key, item) in existingConfigItems)
        {
            if (item is null || item.Version == 0 || !key.EndsWith("/config", StringComparison.Ordinal))
                continue;

            // Клэйм-проверка version(config)==0 для имени заявки выполняется до разбора
            // значения: нечитаемый config с Version > 0 всё равно занимает имя
            // (arch/s3worker/07-api.md §1/§3, arch/s3-clusters/02-keys.md §3).
            if (string.Equals(key, ownConfigKey, StringComparison.Ordinal))
            {
                statusCode = 409;
                return Result<CreateClusterRequest>.Failed(new ApplicationException("cluster name collision"));
            }

            var parsed = TryParseConfig(Decode(item.ValueB64));
            if (!parsed.IsSuccess)
            {
                // Единственность etcd_backup=true нельзя подтвердить по нечитаемому config:
                // консервативно 409, чтобы не создать второй бэкапный кластер поверх него.
                if (request.EtcdBackup == true)
                {
                    statusCode = 409;
                    return Result<CreateClusterRequest>.Failed(
                        new ApplicationException("unreadable existing config blocks etcd_backup create", parsed.Error!));
                }
                continue; // битый JSON чужого config не блокирует обычную заявку и не роняет тик
            }

            if (request.EtcdBackup == true && parsed.Value.EtcdBackup == true)
            {
                statusCode = 409;
                return Result<CreateClusterRequest>.Failed(new ApplicationException("etcd_backup collision"));
            }
        }

        // Полнота спец-пары env требует только etcd-backup кластер.
        if (request.EtcdBackup == true
            && (string.IsNullOrWhiteSpace(specialPair.AccessKey)
                || string.IsNullOrWhiteSpace(specialPair.SecretKey)))
        {
            statusCode = 422;
            return Result<CreateClusterRequest>.Failed(new ApplicationException("etcd-backup special pair is incomplete"));
        }

        statusCode = 200;
        return Result<CreateClusterRequest>.Success(request);
    }

    private static string Decode(string valueB64)
    {
        try
        {
            return DomainJson.Decode(valueB64);
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    private static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);
}
