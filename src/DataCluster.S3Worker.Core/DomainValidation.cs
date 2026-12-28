using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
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

    // Имя бакета: 3–63 символа [a-z0-9-], края — буква/цифра
    // (OwnS3/arch/owns3/03-protocol.md §6, arch/s3worker/08-operability.md §5).
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]\\z", RegexOptions.CultureInvariant)]
    private static partial Regex BucketNameRegex();

    [GeneratedRegex("^([1-9][0-9]*)Gi\\z", RegexOptions.CultureInvariant)]
    private static partial Regex GiBRegex();

    public static bool IsValidName(string? name)
        => name is not null && NameRegex().IsMatch(name);

    public static bool IsValidBucketName(string? name)
        => name is not null && BucketNameRegex().IsMatch(name);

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

    // Чистая проверка каноничности secrets: root-пара и обязательные access keys
    // backups(read-write) + panel(read-only). Толерантный TryParseSecrets не меняется
    // (arch/s3-clusters/02-keys.md §2–§3).
    public static bool IsCanonicalSecrets(ClusterSecrets? secrets)
    {
        if (secrets is null || !HasText(secrets.RootUser) || !HasText(secrets.RootPassword))
            return false;
        var keys = secrets.AccessKeys;
        if (keys is null)
            return false;

        return keys.Any(k => k is not null && k.Name == "backups" && k.Policy == "read-write"
                && HasText(k.AccessKey) && HasText(k.SecretKey))
            && keys.Any(k => k is not null && k.Name == "panel" && k.Policy == "read-only"
                && HasText(k.AccessKey) && HasText(k.SecretKey));
    }

    // pki/ca: {"name","publicKeyPem","private_key_pem"} с проверкой соответствия
    // приватного ключа публичному (arch/s3-clusters/02-keys.md §1–§2).
    // Диагностика не содержит PEM и значений полей.
    public static Result<ClusterCaMaterial> TryParseCa(string value)
    {
        try
        {
            using var doc = JsonDocument.Parse(value);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return Result<ClusterCaMaterial>.Failed(new ApplicationException("pki/ca JSON is not an object"));

            var name = FindProperty(doc.RootElement, "name");
            var publicPem = FindProperty(doc.RootElement, "publicKeyPem");
            var privatePem = FindProperty(doc.RootElement, "private_key_pem", "caPrivateKeyPem");
            if (name is null || publicPem is null || privatePem is null
                || name.Value.ValueKind != JsonValueKind.String
                || publicPem.Value.ValueKind != JsonValueKind.String
                || privatePem.Value.ValueKind != JsonValueKind.String)
            {
                return Result<ClusterCaMaterial>.Failed(
                    new ApplicationException("pki/ca fields are missing or invalid"));
            }

            var caName = name.Value.GetString();
            var pub = NormalizePem(publicPem.Value.GetString());
            var priv = NormalizePem(privatePem.Value.GetString());
            if (!HasText(caName) || !HasText(pub) || !HasText(priv))
                return Result<ClusterCaMaterial>.Failed(new ApplicationException("pki/ca fields are empty"));

            if (!KeyPairsMatch(pub, priv))
            {
                return Result<ClusterCaMaterial>.Failed(
                    new ApplicationException("pki/ca private key does not match publicKeyPem"));
            }

            return Result<ClusterCaMaterial>.Success(new ClusterCaMaterial(caName!, pub, priv));
        }
        catch (Exception e) when (e is JsonException or ArgumentException or CryptographicException or NotSupportedException)
        {
            return Result<ClusterCaMaterial>.Failed(new ApplicationException("pki/ca is invalid"));
        }
    }

    // pki/orchestrator и nodes/<I>/pki: {"certificate","private_key_pem"},
    // где certificate — экранированная JSON-строка PeerCertificate.
    // Семантику сертификата проверяет PkiStore, парсер домена остаётся толерантным.
    public static Result<ClusterIssuedPki> TryParseIssuedPki(string value)
    {
        try
        {
            using var doc = JsonDocument.Parse(value);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return Result<ClusterIssuedPki>.Failed(new ApplicationException("issued pki JSON is not an object"));

            var certificate = FindProperty(doc.RootElement, "certificate");
            var privatePem = FindProperty(doc.RootElement, "private_key_pem", "privateKeyPem");
            if (certificate is null || certificate.Value.ValueKind != JsonValueKind.String
                || privatePem is null || privatePem.Value.ValueKind != JsonValueKind.String)
            {
                return Result<ClusterIssuedPki>.Failed(
                    new ApplicationException("issued pki fields are missing or invalid"));
            }

            var certificateJson = certificate.Value.GetString();
            var privateKeyPem = NormalizePem(privatePem.Value.GetString());
            if (!HasText(certificateJson) || !HasText(privateKeyPem))
                return Result<ClusterIssuedPki>.Failed(new ApplicationException("issued pki fields are empty"));

            return Result<ClusterIssuedPki>.Success(
                new ClusterIssuedPki(certificateJson!, privateKeyPem));
        }
        catch (JsonException)
        {
            return Result<ClusterIssuedPki>.Failed(new ApplicationException("issued pki JSON is invalid"));
        }
    }

    public static Result<IReadOnlyDictionary<string, PortAllocRecord>> TryParsePortAlloc(string value)
        => DomainJson.TryParse<IReadOnlyDictionary<string, PortAllocRecord>>(value);

    public static Result<WorkJournalRecord> TryParseWorkJournal(string value)
        => DomainJson.TryParse<WorkJournalRecord>(value);

    // Чтение скалярных ключей домена: plain-строка без JSON-квотирования
    // (arch/s3-clusters/02-keys.md §1–§2); пустое значение невалидно.
    public static Result<string> TryParseString(string value)
        => string.IsNullOrWhiteSpace(value)
            ? Result<string>.Failed(new ApplicationException("scalar string is empty"))
            : Result<string>.Success(value);

    // Толерантные парсеры этапа 11: граф репликации, denylist (массив имён),
    // статусы наблюдения и метки заявок (arch/s3-clusters/02-keys.md §1–§2,
    // 03-observation-statuses.md §1–§2, 08-coordination.md §1).
    public static Result<IReadOnlyList<LinkPair>> TryParseLinks(string value)
        => DomainJson.TryParse<IReadOnlyList<LinkPair>>(value);

    public static Result<IReadOnlyList<string>> TryParseDenylist(string value)
        => DomainJson.TryParse<IReadOnlyList<string>>(value);

    public static Result<ConnectivityStatus> TryParseConnectivity(string value)
        => DomainJson.TryParse<ConnectivityStatus>(value);

    public static Result<SyncStatus> TryParseSyncStatus(string value)
        => DomainJson.TryParse<SyncStatus>(value);

    public static Result<RequestStamp> TryParseRequestStamp(string value)
        => DomainJson.TryParse<RequestStamp>(value);

    // Валидация графа: оба имени существуют, a≠b, пары уникальны как
    // неупорядоченные (Ordinal) — arch/s3worker/07-api.md §3,
    // arch/s3-clusters/02-keys.md §1.
    public static bool IsValidLinks(
        IReadOnlyList<LinkPair> links, IReadOnlyCollection<string> nodeNames)
    {
        if (links is null)
            return false;
        var nodes = new HashSet<string>(nodeNames ?? [], StringComparer.Ordinal);
        var seen = new HashSet<(string, string)>();
        foreach (var link in links)
        {
            if (link?.A is null || link.B is null
                || string.Equals(link.A, link.B, StringComparison.Ordinal)
                || !nodes.Contains(link.A) || !nodes.Contains(link.B))
                return false;

            var pair = string.CompareOrdinal(link.A, link.B) <= 0
                ? (link.A, link.B)
                : (link.B, link.A);
            if (!seen.Add(pair))
                return false;
        }

        return true;
    }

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

    private static JsonElement? FindProperty(JsonElement obj, params string[] names)
    {
        foreach (var property in obj.EnumerateObject())
        {
            foreach (var name in names)
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    return property.Value;
            }
        }
        return null;
    }

    private static string NormalizePem(string? pem)
        => pem is null ? string.Empty : pem.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static bool KeyPairsMatch(string publicPem, string privatePem)
    {
        using var publicKey = ECDsa.Create();
        using var privateKey = ECDsa.Create();
        publicKey.ImportFromPem(publicPem);
        privateKey.ImportFromPem(privatePem);
        return publicKey.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(privateKey.ExportSubjectPublicKeyInfo());
    }
}
