using DataCluster.Shared.Core.Docker;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Membership;

/// <summary>Спецификация managed-узла &lt;name&gt; (arch/etcdnode/04-placement.md §2):
/// CMD образа — supervisord; ETCD_ARGS — флаги etcd; env — РОВНО 8 ключей
/// (arch/etcdnode/01-agent.md §3): ETCD_ARGS, ETCDNODE_ROLE, TLS-материал API
/// (ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA,CLIENT_CERT,CLIENT_KEY} из
/// options.ApiTlsMaterial, PutIf) и DC_IMAGE_TAG (тег ветки из
/// options.ImageTag, arch/etcdnode/processes/m-branch-image-tag.md §1).
/// Конфигурация агента — /settings/** в etcd.
/// Материал полностью отсутствует (все поля null) — HasMaterial=false: вызывающий
/// (тик доводки) отклоняет тик с логом и повторяет следующим (ApiTlsProcess
/// перевыпустит ключ).</summary>
public static class EtcdNodeSpecBuilder
{
    public static (bool HasMaterial, string[] Cmd, IReadOnlyDictionary<string, string> Env) Build(
        string nodeName, EtcdProvisioningOptions options, string? initialCluster = null)
    {
        // client advertise — имя узла сети контура (arch/etcdnode/04-placement.md §2.1):
        // публикаций нет, наружных host-адресов нет.
        var clientAdvertise = $"http://{nodeName}:2379";
        var args = new List<string>
        {
            $"--name={nodeName}",
            "--data-dir=/etcd-data",
            "--listen-peer-urls=http://0.0.0.0:2380",
            "--listen-client-urls=http://0.0.0.0:2379",
            $"--initial-advertise-peer-urls=http://{nodeName}:2380",
            $"--advertise-client-urls={clientAdvertise}",
            "--initial-cluster-state=existing",
        };
        if (initialCluster is { Length: > 0 }) args.Add($"--initial-cluster={initialCluster}");
        args.AddRange([
            "--heartbeat-interval=250",
            "--election-timeout=2000",
            "--auto-compaction-retention=1",
            "--quota-backend-bytes=8589934592",
        ]);

        // Env managed-узла (arch/etcdnode/01-agent.md §3): РОВНО 8 ключей при
        // полном материале — ETCD_ARGS + ETCDNODE_ROLE=managed + DC_IMAGE_TAG
        // + TLS-материал API. Тег ветки передаётся seed/лидером, чтобы агент
        // managed-узла поднимал datacluster/s3worker с тем же тегом
        // (m-branch-image-tag.md §1, 11-workers.md §5).
        // Имя узла/advertise-URL агент вычисляет из hostname контейнера (спека —
        // ContainerSpec.Hostname = имени узла); остальная конфигурация —
        // /settings/** в etcd.
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ETCD_ARGS"] = string.Join(' ', args),
            ["ETCDNODE_ROLE"] = "managed",
            [BranchImageName.TagEnvVar] = BranchImageName.FromEnvironment(options.ImageTag),
        };

        // TLS-материал API (01 §3, 09-api-sections.md §3): PutIf — пустое/null
        // значение не пишется (частичный материал — только заполненные ключи).
        var tls = options.ApiTlsMaterial;
        PutIf(env, "ETCDNODE_API_TLS_CERT", tls?.ServerCertPem);
        PutIf(env, "ETCDNODE_API_TLS_KEY", tls?.ServerKeyPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CA", tls?.ClientCaPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_CERT", tls?.ClientCertPem);
        PutIf(env, "ETCDNODE_API_TLS_CLIENT_KEY", tls?.ClientKeyPem);

        // Материал полностью отсутствует (все поля null) — вызывающий отклоняет
        // тик (контейнер без TLS-материла не стартует API; ApiTlsProcess
        // перевыпустит ключ — следующий тик доводки).
        var hasMaterial = tls is not null
            && (tls.ServerCertPem is not null || tls.ServerKeyPem is not null
                || tls.ClientCaPem is not null || tls.ClientCertPem is not null
                || tls.ClientKeyPem is not null);

        return (hasMaterial, [], env); // Cmd пуст: контейнер стартует CMD образа (supervisord)
    }

    private static void PutIf(IDictionary<string, string> env, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value))
            env[key] = value;
    }

    public static string InitialCluster(IReadOnlyList<EtcdMember> members, string nodeName)
    {
        var entries = members
            .Where(m => m.Name is { Length: > 0 })
            .Select(m => $"{m.Name}={m.PeerUrls.FirstOrDefault()}")
            .Where(e => !e.EndsWith("=", StringComparison.Ordinal))
            .Append($"{nodeName}=http://{nodeName}:2380");
        return string.Join(",", entries.Distinct(StringComparer.Ordinal));
    }
}
