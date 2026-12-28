using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Реализации швов этапов 10–11 в этапе 9 (arch/s3worker/processes/a-provisioning.md
// P2/P3/P4, arch/s3worker/processes/c-node-supervisor.md): секреты, бакеты и mesh
// не генерируются и не перезаписываются вслепую; фазы фиксируются в журнале без
// значений секретов, автоматы A/B/C при подключении реальных провайдеров не меняются.
public sealed class DeferredSecretsProvider : IClusterSecretsProvider
{
    private readonly ClusterClaims? _claims;
    private readonly string _workerInstance;
    private readonly string _op;
    private readonly TimeProvider _time;
    private readonly SettingsRepository? _repository;

    public DeferredSecretsProvider(
        ClusterClaims? claims = null,
        string workerInstance = "",
        string op = "provision",
        TimeProvider? time = null,
        SettingsRepository? repository = null)
    {
        _claims = claims;
        _workerInstance = workerInstance;
        _op = op;
        _time = time ?? TimeProvider.System;
        _repository = repository;
    }

    // put-if-absent в этапе 10; в этапе 9 — Success(null) + journal «secrets-deferred»
    // без записи ключа /s3/clusters/<C>/secrets, P2 продолжает и P5 публикует endpoints.
    public ValueTask<Result<ClusterSecrets?>> EnsureAsync(string cluster, CancellationToken ct)
        => DiagnosticAsync(cluster, ct);

    public ValueTask<Result<ClusterSecrets?>> TryReadAsync(string cluster, CancellationToken ct)
        => DiagnosticAsync(cluster, ct);

    private async ValueTask<Result<ClusterSecrets?>> DiagnosticAsync(string cluster, CancellationToken ct)
    {
        if (_claims is not null && _workerInstance.Length > 0)
        {
            // Диагностика права не перезаписывать waiting-nodes и сбрасывать first_seen
            // бюджета NodeBootSec (arch/s3worker/processes/a-provisioning.md:102-103).
            if (await IsWaitingNodesAsync(cluster, ct))
                return Result<ClusterSecrets?>.Success(null);
            var journal = await _claims.WriteJournalAsync(
                cluster, _op, "secrets-deferred", _workerInstance,
                _time.GetUtcNow().ToUnixTimeSeconds(), ct: ct);
            if (!journal.IsSuccess)
                return journal.Error!;
        }
        return Result<ClusterSecrets?>.Success(null);
    }

    private async ValueTask<bool> IsWaitingNodesAsync(string cluster, CancellationToken ct)
    {
        if (_repository is null)
            return false;
        var item = await _repository.ReadModRevisionAsync(ClusterClaims.WorkKey(cluster), ct);
        if (!item.IsSuccess || item.Value is null)
            return false;
        try
        {
            var parsed = DomainValidation.TryParseWorkJournal(DomainJson.Decode(item.Value.ValueB64));
            return parsed.IsSuccess && parsed.Value.Phase == "waiting-nodes";
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

// Базовый env инстанса ownS3 (arch/s3worker/processes/a-provisioning.md P2,
// arch/s3worker/04-security.md §3): каталог данных и логический advertised-endpoint.
// Секреты и PKI добавляются швом в этапе 10 без правки DockerNodeGateway.
public sealed class BaseInstanceEnvComposer : IInstanceEnvComposer
{
    public ValueTask<Result<IReadOnlyDictionary<string, string>>> ComposeAsync(
        string cluster, string instance, string dns, CancellationToken ct)
        => ValueTask.FromResult(Result<IReadOnlyDictionary<string, string>>.Success(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["OWNS3_DATA_DIR"] = "/data",
                ["OWNS3_REPLICATION_ADVERTISED_ENDPOINT"] = $"http://{dns}:{DockerNodeGateway.S3Port}",
            }));
}

// Шов P3: создание бакетов и etcd-слепка — этап 10 (S3Worker:Bucket, etcd-backups).
public sealed class DeferredBucketProvisioner : IBucketProvisioner
{
    private readonly ClusterClaims? _claims;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;

    public DeferredBucketProvisioner(
        ClusterClaims? claims = null, string workerInstance = "", TimeProvider? time = null)
    {
        _claims = claims;
        _workerInstance = workerInstance;
        _time = time ?? TimeProvider.System;
    }

    public async ValueTask<Result> EnsureAsync(
        string cluster, string dns, ClusterSecrets secrets, bool etcdBackup, CancellationToken ct)
    {
        if (_claims is not null && _workerInstance.Length > 0)
        {
            var journal = await _claims.WriteJournalAsync(
                cluster, "provision", "buckets-deferred", _workerInstance,
                _time.GetUtcNow().ToUnixTimeSeconds(), ct: ct);
            if (!journal.IsSuccess)
                return journal.Error!;
        }
        return Result.Success();
    }
}

// Шов P4: доводка mesh (links/denylist) — этап 11; отказ P4 не отменяет P5.
public sealed class DeferredMeshGovernor : IMeshGovernor
{
    private readonly ClusterClaims? _claims;
    private readonly string _workerInstance;
    private readonly TimeProvider _time;

    public DeferredMeshGovernor(
        ClusterClaims? claims = null, string workerInstance = "", TimeProvider? time = null)
    {
        _claims = claims;
        _workerInstance = workerInstance;
        _time = time ?? TimeProvider.System;
    }

    public async ValueTask<Result> ConvergeAsync(string cluster, CancellationToken ct)
    {
        if (_claims is not null && _workerInstance.Length > 0)
        {
            var journal = await _claims.WriteJournalAsync(
                cluster, "provision", "mesh-deferred", _workerInstance,
                _time.GetUtcNow().ToUnixTimeSeconds(), ct: ct);
            if (!journal.IsSuccess)
                return journal.Error!;
        }
        return Result.Success();
    }
}
