using System.Security.Cryptography;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Хранилище пер-кластерных кредов клиентской S3-грани
// (arch/s3worker/04-security.md §1, arch/s3-clusters/06-secrets.md §1–§2).
// Все чтения и записи идут только через канал 3 (SettingsRepository): канал не
// поддерживает условную запись, поэтому put-if-absent выполняется как
// «чтение → проверка отсутствия → запись → послезаписная сверка» под живым
// клэймом кластера; проигрыш гонки → re-read, первый записавший — истина.
// Диагностика содержит только имена ключей/переменных, никогда значения секретов.
public sealed class ClusterSecretsStore : IClusterSecretsProvider
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private const int ValueLength = 32;

    private readonly SettingsRepository _repository;
    private readonly (string AccessKey, string SecretKey) _specialPair;
    private readonly Func<string, string?> _getenv;

    public ClusterSecretsStore(
        SettingsRepository repository,
        (string AccessKey, string SecretKey) specialPair,
        Func<string, string?>? getenv = null)
    {
        _repository = repository;
        _specialPair = specialPair;
        _getenv = getenv ?? Environment.GetEnvironmentVariable;
    }

    public async ValueTask<Result<ClusterSecrets?>> EnsureAsync(string cluster, CancellationToken ct)
    {
        var secretsKey = SecretsKey(cluster);
        var existing = await _repository.ReadModRevisionAsync(secretsKey, ct);
        if (!existing.IsSuccess)
            return existing.Error!;
        if (existing.Value is not null)
            return ParseSecrets(existing.Value, secretsKey);

        var configKey = ConfigKey(cluster);
        var configItem = await _repository.ReadModRevisionAsync(configKey, ct);
        if (!configItem.IsSuccess)
            return configItem.Error!;
        if (configItem.Value is null)
            return Fail<ClusterSecrets?>($"{configKey} is absent, secrets are not generated");

        var decoded = Decode(configItem.Value, configKey);
        if (!decoded.IsSuccess)
            return decoded.Error!;
        var config = DomainValidation.TryParseConfig(decoded.Value);
        if (!config.IsSuccess || !HasText(config.Value.Platform) || config.Value.CreatedUnix <= 0)
            return Fail<ClusterSecrets?>($"{configKey} is invalid");

        var etcdBackup = config.Value.EtcdBackup == true;
        var special = EffectiveSpecialPair();
        if (etcdBackup && (!HasText(special.AccessKey) || !HasText(special.SecretKey)))
        {
            return Fail<ClusterSecrets?>(
                $"etcd-backup cluster requires full {S3WorkerEnv.EtcdBackupAccessKeyEnv}/" +
                $"{S3WorkerEnv.EtcdBackupSecretKeyEnv} pair");
        }

        var generated = Generate(cluster, etcdBackup, special);
        var written = await _repository.WriteObjectsAsync([(secretsKey, generated)], ct);
        if (!written.IsSuccess)
            return written.Error!;

        // Послезаписная сверка: чужой first-writer остаётся источником правды.
        var after = await _repository.ReadModRevisionAsync(secretsKey, ct);
        if (!after.IsSuccess)
            return after.Error!;
        if (after.Value is null)
            return Fail<ClusterSecrets?>($"{secretsKey} disappeared after write, retry on next tick");
        return ParseSecrets(after.Value, secretsKey);
    }

    public async ValueTask<Result<ClusterSecrets?>> TryReadAsync(string cluster, CancellationToken ct)
    {
        var secretsKey = SecretsKey(cluster);
        var item = await _repository.ReadModRevisionAsync(secretsKey, ct);
        if (!item.IsSuccess)
            return item.Error!;
        if (item.Value is null)
            return Result<ClusterSecrets?>.Success(null);
        return ParseSecrets(item.Value, secretsKey);
    }

    // Ротация (arch/s3worker/04-security.md §1, processes/h-credentials-rotator.md H3):
    // однократный перевыпуск root_password и обоих access keys по mod_revision,
    // замена ключа целиком одной батч-записью и послезаписная сверка.
    // Отсутствие/битость/неполнота existing-ключа — отказ без тихой перегенерации;
    // проигрыш RMW — waiting-secrets (ретрай тиком). Диагностика без значений.
    public async ValueTask<Result<ClusterSecrets?>> RotateAsync(string cluster, CancellationToken ct)
    {
        var secretsKey = SecretsKey(cluster);
        var existing = await _repository.ReadModRevisionAsync(secretsKey, ct);
        if (!existing.IsSuccess)
            return existing.Error!;
        if (existing.Value is null)
            return Fail<ClusterSecrets?>($"{secretsKey} is absent, secrets are not regenerated");
        var current = ParseSecrets(existing.Value, secretsKey);
        if (!current.IsSuccess)
            return current.Error!;

        // config обязателен: без него нельзя определить etcd_backup и,
        // значит, нельзя решить, подставлять ли спец-пару вместо генерации backups.
        var configKey = ConfigKey(cluster);
        var configItem = await _repository.ReadModRevisionAsync(configKey, ct);
        if (!configItem.IsSuccess)
            return configItem.Error!;
        if (configItem.Value is null)
            return Fail<ClusterSecrets?>($"{configKey} is absent, secrets are not rotated");
        var decoded = Decode(configItem.Value, configKey);
        if (!decoded.IsSuccess)
            return decoded.Error!;
        var config = DomainValidation.TryParseConfig(decoded.Value);
        if (!config.IsSuccess || !HasText(config.Value.Platform))
            return Fail<ClusterSecrets?>($"{configKey} is invalid");
        var etcdBackup = config.Value.EtcdBackup == true;

        var special = EffectiveSpecialPair();
        if (etcdBackup && (!HasText(special.AccessKey) || !HasText(special.SecretKey)))
        {
            return Fail<ClusterSecrets?>(
                $"etcd-backup cluster requires full {S3WorkerEnv.EtcdBackupAccessKeyEnv}/" +
                $"{S3WorkerEnv.EtcdBackupSecretKeyEnv} pair");
        }

        // Канал 3 не поддерживает условную запись: сверка mod_revision непосредственно
        // перед заменой и послезаписная сверка закрывают окно конкурентной записи.
        var fresh = await _repository.ReadModRevisionAsync(secretsKey, ct);
        if (!fresh.IsSuccess)
            return fresh.Error!;
        if (fresh.Value is null || fresh.Value.ModRevision != existing.Value.ModRevision)
            return Fail<ClusterSecrets?>("waiting-secrets: secrets mod_revision changed, retry next tick");
        var freshParsed = ParseSecrets(fresh.Value, secretsKey);
        if (!freshParsed.IsSuccess)
            return freshParsed.Error!;

        var generated = Generate(cluster, etcdBackup, special);
        var ownJson = DomainJson.Canonical(generated);
        var written = await _repository.WriteObjectsAsync([(secretsKey, generated)], ct);
        if (!written.IsSuccess)
            return Fail<ClusterSecrets?>("waiting-secrets: secrets write failed, retry next tick");

        // Послезаписная сверка: чужой writer, перекрывший нашу запись, остаётся
        // источником правды (проигрыш RMW → waiting-secrets, ретрай тиком).
        var after = await _repository.ReadModRevisionAsync(secretsKey, ct);
        if (!after.IsSuccess)
            return after.Error!;
        if (after.Value is null || after.Value.ModRevision == existing.Value.ModRevision)
            return Fail<ClusterSecrets?>("waiting-secrets: secrets write did not persist, retry next tick");
        string afterJson;
        try
        {
            afterJson = DomainJson.Decode(after.Value.ValueB64);
        }
        catch (FormatException)
        {
            return Fail<ClusterSecrets?>($"{secretsKey} value_b64 is invalid, retry next tick");
        }
        if (!string.Equals(afterJson, ownJson, StringComparison.Ordinal))
            return Fail<ClusterSecrets?>("waiting-secrets: secrets were changed by another writer, retry next tick");
        return ParseSecrets(after.Value, secretsKey);
    }

    // Отсутствие/битость/неполнота ключа существующего кластера — отказ без
    // тихой перегенерации (живые инстансы разошлись бы с ключом в etcd).
    private static Result<ClusterSecrets?> ParseSecrets(SettingsReadItem item, string key)
    {
        var decoded = Decode(item, key);
        if (!decoded.IsSuccess)
            return decoded.Error!;
        var parsed = DomainValidation.TryParseSecrets(decoded.Value);
        if (!parsed.IsSuccess || !DomainValidation.IsCanonicalSecrets(parsed.Value))
            return Fail<ClusterSecrets?>($"{key} is invalid or incomplete");
        return Result<ClusterSecrets?>.Success(parsed.Value);
    }

    private static Result<string> Decode(SettingsReadItem item, string key)
    {
        try
        {
            return Result<string>.Success(DomainJson.Decode(item.ValueB64));
        }
        catch (FormatException)
        {
            return Fail<string>($"{key} value_b64 is invalid");
        }
    }

    private static ClusterSecrets Generate(
        string cluster, bool etcdBackup, (string AccessKey, string SecretKey) special)
        => new(
            $"s3w-{cluster}-root",
            NewValue(),
            [
                new ClusterAccessKey(
                    "backups",
                    etcdBackup ? special.AccessKey : NewValue(),
                    etcdBackup ? special.SecretKey : NewValue(),
                    "read-write"),
                new ClusterAccessKey("panel", NewValue(), NewValue(), "read-only"),
            ]);

    // CSPRNG, ровно 32 символа [A-Za-z0-9] — без спецсимволов для env и SigV4.
    private static string NewValue()
    {
        Span<char> chars = stackalloc char[ValueLength];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }

    // Явная пара из конструктора имеет приоритет; при её отсутствии значения
    // читаются из env через инъецированный getenv (полупара не допустима).
    private (string AccessKey, string SecretKey) EffectiveSpecialPair()
    {
        var access = Trim(_specialPair.AccessKey);
        var secret = Trim(_specialPair.SecretKey);
        if (access.Length > 0 || secret.Length > 0)
            return (access, secret);
        return (Trim(_getenv(S3WorkerEnv.EtcdBackupAccessKeyEnv)),
            Trim(_getenv(S3WorkerEnv.EtcdBackupSecretKeyEnv)));
    }

    private static string Trim(string? value) => value?.Trim() ?? string.Empty;

    private static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);

    private static string SecretsKey(string cluster) => $"{SettingsClient.ClustersPrefix}{cluster}/secrets";

    private static string ConfigKey(string cluster) => $"{SettingsClient.ClustersPrefix}{cluster}/config";

    private static Result<T> Fail<T>(string message)
        => Result<T>.Failed(new ApplicationException(message));
}
