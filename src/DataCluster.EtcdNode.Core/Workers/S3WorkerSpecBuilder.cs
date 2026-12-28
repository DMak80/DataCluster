using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DataCluster.EtcdNode.Core.Workers;

/// <summary>Спецификация одного контейнера s3worker без портов и без
/// серверного серта в env (arch/etcdnode/11-workers.md §2/§3/§5).</summary>
public sealed record S3WorkerContainerSpec(
    string Image = "",
    string Name = "",
    string Hostname = "",
    string Network = "",
    IReadOnlyDictionary<string, string> Env = null!,
    IReadOnlyDictionary<string, string> Labels = null!,
    IReadOnlyList<string> Binds = null!,
    string RestartPolicy = "");

/// <summary>Чистое построение спецификации контейнера s3worker по
/// arch/etcdnode/11-workers.md §5: тег ветки DC_IMAGE_TAG без фоллбека на
/// фиксированный тег, 16 строчных hex CSPRNG, ровно 8 env (клиентский серт,
/// спец-пара, адреса EtcdNode, instance/advertise), 3 метки атрибуции,
/// docker.sock и явная политика перезапуска "no".</summary>
public static class S3WorkerSpecBuilder
{
    public const string ImageRepository = "datacluster/s3worker";
    public const string DockerSocketBind = "/var/run/docker.sock:/var/run/docker.sock";
    public const int ApiPort = 8080;

    public const string ClientCertEnv = "S3WORKER_API__TLS__CLIENT_CERT";
    public const string ClientKeyEnv = "S3WORKER_API__TLS__CLIENT_KEY";
    public const string ClientCaPemEnv = "S3WORKER_API__TLS__CLIENT_CA_PEM";
    public const string AccessKeyEnv = "S3W_ETCD_BACKUP_ACCESSKEY";
    public const string SecretKeyEnv = "S3W_ETCD_BACKUP_SECRETKEY";
    public const string EtcdNodesEnv = "S3WORKER_API__ETCD_NODES";
    public const string InstanceEnv = "S3WORKER_API__INSTANCE";
    public const string AdvertiseUrlEnv = "S3WORKER_API__ADVERTISE_URL";

    private const int MaxNameAttempts = 16;

    /// <summary>Разрешённый docker-тег по
    /// arch/etcdnode/processes/m-branch-image-tag.md §1; пустой или невалидный
    /// тег → fail-fast без дефолтного тега.</summary>
    public static string ResolveImage(string tag)
    {
        if (string.IsNullOrEmpty(tag)
            || !Regex.IsMatch(tag, @"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z", RegexOptions.CultureInvariant))
        {
            throw new InvalidOperationException("DC_IMAGE_TAG is required");
        }

        return $"{ImageRepository}:{tag}";
    }

    public static S3WorkerContainerSpec Build(
        string imageTag,
        string network,
        string accessKey,
        string secretKey,
        string clientCertPem,
        string clientKeyPem,
        string clientCaPem,
        string etcdNodes,
        Func<string, bool>? nameExists = null)
    {
        var image = ResolveImage(imageTag);

        if (string.IsNullOrWhiteSpace(network))
            throw new ArgumentException("network is required", nameof(network));
        if (string.IsNullOrEmpty(accessKey) || string.IsNullOrEmpty(secretKey))
            throw new InvalidOperationException("S3W_ETCD_BACKUP pair is incomplete");
        if (string.IsNullOrEmpty(clientCertPem)
            || string.IsNullOrEmpty(clientKeyPem)
            || string.IsNullOrEmpty(clientCaPem))
        {
            throw new InvalidOperationException("s3worker client cert material is incomplete");
        }

        var nodes = etcdNodes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (nodes.Length == 0 || nodes.Any(n => !IsHttpsUrl(n)))
            throw new InvalidOperationException("current EtcdNode API URLs are required");

        string? name = null;
        for (var attempt = 0; attempt < MaxNameAttempts; attempt++)
        {
            var candidate = $"s3worker-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()}";
            if (nameExists?.Invoke(candidate) != true)
            {
                name = candidate;
                break;
            }
        }

        if (name is null)
            throw new InvalidOperationException("s3worker name generation exhausted");

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ClientCertEnv] = clientCertPem,
            [ClientKeyEnv] = clientKeyPem,
            [ClientCaPemEnv] = clientCaPem,
            [AccessKeyEnv] = accessKey,
            [SecretKeyEnv] = secretKey,
            [EtcdNodesEnv] = string.Join(';', nodes),
            [InstanceEnv] = name,
            [AdvertiseUrlEnv] = $"https://{name}:{ApiPort}",
        };

        return new S3WorkerContainerSpec
        {
            Image = image,
            Name = name,
            Hostname = name,
            Network = network,
            Env = env,
            Labels = WorkerAttribution.LabelsFor("s3worker", name),
            Binds = [DockerSocketBind],
            RestartPolicy = "no",
        };
    }

    private static bool IsHttpsUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrEmpty(uri.Host);
}
