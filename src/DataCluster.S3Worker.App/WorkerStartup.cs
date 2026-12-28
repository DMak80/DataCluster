using DataCluster.Shared.Core;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.Core;

namespace DataCluster.S3Worker.App;

// Автомат старта arch/s3worker/processes/i-worker-startup.md §2:
// DISCOVER_ETCD → REQUEST_SERVER_CERT с перебором живых адресов и тиком 5 с.
// При 400 — терминальный отказ без PEM; при 503/сетевых отказах повторяет;
// сертификат/ключ не логируются.
public static class WorkerStartup
{
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    // Имя per-install бакета приходит из /settings/s3worker/bucket, записанного
    // EtcdNode при создании воркера как etcd-<installationId>; канал 3
    // (POST /api/s3worker/settings/read), прямого доступа к etcd нет
    // (arch/s3worker/processes/i-worker-startup.md §1,
    // arch/s3worker/08-operability.md §5).
    public static async ValueTask<Result<string>> ReadBucketNameAsync(
        S3WorkerOptions options, HttpClient http, CancellationToken ct)
    {
        var repository = new SettingsRepository(http, options.EtcdNodes);
        var read = await repository.ReadRawAsync([SettingsClient.BucketKey], ct);
        if (!read.IsSuccess)
            return Result<string>.Failed(new ApplicationException(
                "settings channel unavailable: /settings/s3worker/bucket"));
        if (!read.Value.TryGetValue(SettingsClient.BucketKey, out var item))
            return Result<string>.Failed(new ApplicationException(
                "/settings/s3worker/bucket is not set by EtcdNode"));

        string bucket;
        try
        {
            bucket = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException)
        {
            return Result<string>.Failed(new ApplicationException(
                "/settings/s3worker/bucket is invalid base64"));
        }

        return DomainValidation.IsValidBucketName(bucket)
            ? Result<string>.Success(bucket)
            : Result<string>.Failed(new ApplicationException(
                "/settings/s3worker/bucket must match S3 bucket name pattern"));
    }

    public static async ValueTask<Result<ServerCertPayload>> AcquireServerCertAsync(
        S3WorkerOptions options, HttpClient http, TimeProvider clock, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var discovered = await EtcdChannel3Client.DiscoverAsync(http, options.EtcdNodes, ct);
            if (discovered.IsSuccess)
            {
                foreach (var node in discovered.Value)
                {
                    var cert = await EtcdChannel3Client.RequestServerCertAsync(
                        http, node.Url, options.Instance, ct);
                    if (!cert.IsSuccess)
                    {
                        // i-worker-startup.md §2: 400 — терминальный FAILED без повтора и без PEM;
                        // 503/сетевые отказы — повтор в цикле.
                        if (cert.Error is ServerCertRejectedException)
                            return Result<ServerCertPayload>.Failed(
                                new ApplicationException("server-cert request rejected: 400"));
                        continue;
                    }

                    try
                    {
                        using var pair = TlsMaterial.LoadPemPair(cert.Value.CertPem, cert.Value.KeyPem);
                        using var ca = TlsMaterial.LoadPem(cert.Value.CaPem);
                        return cert;
                    }
                    catch (Exception)
                    {
                        // i-worker-startup.md §2: невалидный PEM — терминальный FAILED,
                        // повтор только для отказа/503/таймаута; PEM не логируется.
                        return Result<ServerCertPayload>.Failed(
                            new ApplicationException("server-cert response contains invalid PEM"));
                    }
                }
            }

            try
            {
                await Task.Delay(RetryInterval, clock, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }

        return Result<ServerCertPayload>.Failed(
            new ApplicationException("server cert acquisition cancelled"));
    }
}
