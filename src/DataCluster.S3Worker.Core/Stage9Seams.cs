using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Швы этапов 10–11: этап 9 реализует их базовыми отложенными провайдерами
// (Stage9DeferredProviders.cs, Task 4), не переписывая автоматы A/B/C.
public interface IClusterSecretsProvider
{
    // put-if-absent в фазе P2; в этапе 9 — Success(null) + journal «secrets-deferred».
    ValueTask<Result<ClusterSecrets?>> EnsureAsync(string cluster, CancellationToken ct);

    ValueTask<Result<ClusterSecrets?>> TryReadAsync(string cluster, CancellationToken ct);
}

public interface IInstanceEnvComposer
{
    ValueTask<Result<IReadOnlyDictionary<string, string>>> ComposeAsync(
        string cluster, string instance, string dns, CancellationToken ct);
}

public interface IBucketProvisioner
{
    ValueTask<Result> EnsureAsync(
        string cluster, string dns, ClusterSecrets secrets, bool etcdBackup, CancellationToken ct);
}

public interface IMeshGovernor
{
    ValueTask<Result> ConvergeAsync(string cluster, CancellationToken ct);
}
