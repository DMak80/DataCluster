using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Тестовая граница S3-клиента: один клиент на (endpoint, root-креды, бакет).
// Инъецируется в BucketProvisioner для юнитов без Docker.
public interface IBucketClient : IAsyncDisposable
{
    ValueTask<bool> ExistsAsync(CancellationToken ct);

    ValueTask CreateAsync(CancellationToken ct);
}

// Идемпотентный исход CreateBucket: бакет уже создан этим root-пользователем
// (или занят тем же именем при повторном provisioning).
public sealed class BucketAlreadyOwnedException(string errorCode) : Exception(errorCode)
{
    public string ErrorCode { get; } = errorCode;
}

// Идемпотентное создание бакетов на каждом инстансе ownS3
// (arch/s3worker/02-cluster-lifecycle.md §5, arch/s3-clusters/05-platform.md §2,
// arch/s3worker/processes/a-provisioning.md P3): per-install S3Worker:Bucket
// и для etcd-backup кластера фиксированный etcd-backups. Root-кредом из secrets.
// Отказ (таймаут/сеть) → Failed с ретраем тиком P3; диагностика без кредов.
public sealed class BucketProvisioner : IBucketProvisioner
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly string _perInstallBucket;
    private readonly Func<string, string, string, string, IBucketClient> _clientFactory;

    // Порядок аргументов фабрики: (endpoint, rootAccessKey, rootSecretKey, bucket).
    public BucketProvisioner(
        string perInstallBucket,
        Func<string, string, string, string, IBucketClient>? clientFactory = null)
    {
        if (!DomainValidation.IsValidBucketName(perInstallBucket))
            throw new ArgumentException(
                "S3Worker:Bucket is required and must match S3 bucket name pattern",
                nameof(perInstallBucket));
        _perInstallBucket = perInstallBucket;
        _clientFactory = clientFactory ?? ((endpoint, accessKey, secretKey, bucket) =>
            new AwsBucketClient(endpoint, accessKey, secretKey, bucket));
    }

    public async ValueTask<Result> EnsureAsync(
        string cluster, string dns, ClusterSecrets secrets, bool etcdBackup, CancellationToken ct)
    {
        if (secrets is null || string.IsNullOrWhiteSpace(secrets.RootUser)
            || string.IsNullOrWhiteSpace(secrets.RootPassword))
            return Fail($"{SettingsClient.ClustersPrefix}{cluster}/secrets root credentials are missing");

        var endpoint = $"http://{dns}:{DockerNodeGateway.S3Port}";
        var buckets = etcdBackup
            ? new[] { _perInstallBucket, EtcdSnapshotBucket.Name }
            : [_perInstallBucket];

        foreach (var bucket in buckets)
        {
            var client = _clientFactory(endpoint, secrets.RootUser, secrets.RootPassword, bucket);
            await using (client.ConfigureAwait(false))
            {
                try
                {
                    if (await client.ExistsAsync(ct).ConfigureAwait(false))
                        continue;
                    await client.CreateAsync(ct).ConfigureAwait(false);
                }
                catch (Exception e) when (IsAlreadyOwned(e))
                {
                    continue;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e)
                {
                    return Fail($"S3 bucket {bucket} on {endpoint} failed: {Diagnosis(e)}");
                }
            }
        }

        return Result.Success();
    }

    private static bool IsAlreadyOwned(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is BucketAlreadyOwnedException)
                return true;
            if (current is AmazonS3Exception s3 && s3.ErrorCode is
                "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
                return true;
        }
        return false;
    }

    // В сообщение не попадает текст исключения: он может содержать креды.
    private static string Diagnosis(Exception error)
        => error is AmazonS3Exception s3 && !string.IsNullOrWhiteSpace(s3.ErrorCode)
            ? s3.ErrorCode
            : error.GetType().Name;

    private static Result Fail(string message)
        => Result.Failed(new ApplicationException(message));

    private sealed class AwsBucketClient : IBucketClient
    {
        private readonly AmazonS3Client _client;
        private readonly string _bucket;

        public AwsBucketClient(string endpoint, string accessKey, string secretKey, string bucket)
        {
            _bucket = bucket;
            var config = new AmazonS3Config
            {
                ServiceURL = endpoint,
                ForcePathStyle = true,
                Timeout = RequestTimeout,
                MaxErrorRetry = 0,
            };
            _client = new AmazonS3Client(new BasicAWSCredentials(accessKey, secretKey), config);
        }

        public async ValueTask<bool> ExistsAsync(CancellationToken ct)
        {
            try
            {
                await _client.HeadBucketAsync(new HeadBucketRequest { BucketName = _bucket }, ct)
                    .ConfigureAwait(false);
                return true;
            }
            catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound
                || e.ErrorCode is "NoSuchBucket" or "NotFound")
            {
                return false;
            }
        }

        public async ValueTask CreateAsync(CancellationToken ct)
        {
            try
            {
                await _client.PutBucketAsync(new PutBucketRequest { BucketName = _bucket }, ct)
                    .ConfigureAwait(false);
            }
            catch (AmazonS3Exception e) when (e.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
            {
                throw new BucketAlreadyOwnedException(e.ErrorCode);
            }
        }

        public ValueTask DisposeAsync()
        {
            _client.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
