using System.Globalization;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Единая точка сборки env контейнера инстанса ownS3
// (arch/s3worker/04-security.md §3, arch/s3-clusters/06-secrets.md §2).
// Значения приходят из /s3/clusters/<C>/secrets и пер-кластерного PKI;
// состав mesh в env НЕ передаётся (доводка G). Диагностика не содержит
// значений секретов, PEM и закрытых ключей.
public sealed class InstanceEnvComposer : IInstanceEnvComposer
{
    private readonly IClusterSecretsProvider _secrets;
    private readonly PkiStore _pki;
    private readonly S3WorkerOwnS3Options _ownS3Options;

    public InstanceEnvComposer(
        SettingsRepository repository,
        IClusterSecretsProvider secrets,
        PkiStore pki,
        S3WorkerOwnS3Options ownS3Options)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _pki = pki ?? throw new ArgumentNullException(nameof(pki));
        _ownS3Options = ownS3Options ?? throw new ArgumentNullException(nameof(ownS3Options));
    }

    public async ValueTask<Result<IReadOnlyDictionary<string, string>>> ComposeAsync(
        string cluster, string instance, string dns, CancellationToken ct)
    {
        // Отсутствие/битость/неполнота secrets — отказ без тихой перегенерации
        // (живые инстансы с прежним env разошлись бы с ключом).
        var read = await _secrets.TryReadAsync(cluster, ct);
        if (!read.IsSuccess)
            return Result<IReadOnlyDictionary<string, string>>.Failed(read.Error!);
        var secrets = read.Value;
        if (secrets is null || !DomainValidation.IsCanonicalSecrets(secrets))
            return Fail<IReadOnlyDictionary<string, string>>(
                $"{SettingsClient.ClustersPrefix}{cluster}/secrets is absent or incomplete; no regeneration");

        // Ленивый put-if-absent CA/оркестратора и сертификата инстанса.
        var ca = await _pki.EnsureClusterPkiAsync(cluster, ct);
        if (!ca.IsSuccess)
            return Result<IReadOnlyDictionary<string, string>>.Failed(ca.Error!);
        var issued = await _pki.EnsureNodePkiAsync(cluster, instance, ca.Value, ct);
        if (!issued.IsSuccess)
            return Result<IReadOnlyDictionary<string, string>>.Failed(issued.Error!);

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OWNS3_DATA_DIR"] = "/data",
            ["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"] = $"http://{dns}:{DockerNodeGateway.S3Port}",
            ["OWNS3_ROOT_USER"] = secrets.RootUser,
            ["OWNS3_ROOT_PASSWORD"] = secrets.RootPassword,
            ["OWNS3_REPLICATION_CERT"] = issued.Value.CertificateJson,
            ["OWNS3_REPLICATION_PRIVATE_KEY"] = issued.Value.PrivateKeyPem,
            ["OWNS3_REPLICATION_TRUST_CA"] =
                new OwnS3PeerPki.PeerTrustAnchor(ca.Value.Name, ca.Value.PublicKeyPem).ToJson(),
        };

        var accessKeys = secrets.AccessKeys!;
        for (var i = 0; i < accessKeys.Count; i++)
        {
            var key = accessKeys[i];
            env[$"OWNS3_ACCESS_KEYS__{i}__ACCESSKEY"] = key.AccessKey;
            env[$"OWNS3_ACCESS_KEYS__{i}__SECRETKEY"] = key.SecretKey;
            env[$"OWNS3_ACCESS_KEYS__{i}__POLICY"] = key.Policy;
        }

        // 0 — переменная не ставится: прод-дефолт ownS3 3 ч.
        if (_ownS3Options.ReplicationReconcileIntervalSec > 0)
            env["OWNS3_REPLICATION_RECONCILE_INTERVAL_SECONDS"] =
                _ownS3Options.ReplicationReconcileIntervalSec.ToString(CultureInfo.InvariantCulture);

        return Result<IReadOnlyDictionary<string, string>>.Success(env);
    }

    private static Result<T> Fail<T>(string message)
        => Result<T>.Failed(new ApplicationException(message));
}
