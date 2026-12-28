namespace DataCluster.S3Worker.Core;

// Стендовый сид демо-кластера и общий путь заявки создания
// (arch/s3worker/07-api.md §1, §3, §5). Все записи домена — только через
// одну атомарную батч-операцию канала 3 (POST /api/s3worker/settings).
public static class SeedDemo
{
    public const string ClusterName = "demo";
    private const int StatusCreated = 201;
    private const string DefaultDockerHost = "local";

    public static CreateClusterRequest Request { get; } = new(
        ClusterName,
        DomainValidation.PlatformOwnS3,
        [
            new CreateInstanceRequest("east1",
                new PlacementSelector(DockerHost: DefaultDockerHost),
                new NodeResources("1", "1Gi", "10Gi")),
            new CreateInstanceRequest("east2",
                new PlacementSelector(DockerHost: DefaultDockerHost),
                new NodeResources("1", "1Gi", "10Gi")),
        ]);

    // Идемпотентный сид: 201 при создании, 200 при уже существующем кластере,
    // null при отказе канала 3 (маршрут отдаёт 503).
    public static async ValueTask<(object? Result, bool Created)> RunAsync(
        SettingsRepository repo, CancellationToken ct)
    {
        var created = await CreateClusterAsync(Request, repo, ("", ""), null, ct);
        if (created.StatusCode == StatusCreated)
            return (new { name = ClusterName, created = true, nodes = Request.Instances!.Count }, true);
        if (created.StatusCode is 400 or 409 or 422)
            return (new { name = ClusterName, created = false, nodes = Request.Instances!.Count }, false);
        return (null, false);
    }

    // Заявка создания: клэйм-проверка version(config)==0 и единственность
    // etcd_backup=true, затем одна атомарная батч-запись config и nodes/<I>/*
    // (0 инстансов — только config); отказ канала 3 → 503.
    public static async ValueTask<(int StatusCode, object? Body)> CreateClusterAsync(
        CreateClusterRequest? request,
        SettingsRepository repo,
        (string AccessKey, string SecretKey) specialPair,
        TimeProvider? time = null,
        CancellationToken ct = default)
    {
        var configs = await repo.ReadConfigsAsync(ct);
        if (!configs.IsSuccess)
            return (503, null);

        var validated = DomainValidation.ValidateCreate(request!, configs.Value, specialPair, out var status);
        if (!validated.IsSuccess)
            return (status, null);

        var instances = validated.Value.Instances ?? [];
        var prefix = $"/s3/clusters/{validated.Value.Name}/";
        var createdUnix = (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();
        var config = new ClusterConfig(
            DomainValidation.PlatformOwnS3,
            instances.Count,
            createdUnix,
            validated.Value.EtcdBackup == true ? true : null,
            ClusterConfig.StateNotInitialized);

        List<(string Key, object? Value)> batch = [(prefix + "config", config)];
        foreach (var instance in instances)
        {
            var nodePrefix = $"{prefix}nodes/{instance.Name}/";
            batch.Add((nodePrefix + "placement", instance.Placement));
            batch.Add((nodePrefix + "resources", instance.Resources));
            batch.Add((nodePrefix + "state", ClusterConfig.StateNotInitialized));
        }

        var written = await repo.WriteObjectsAsync(batch, ct);
        if (!written.IsSuccess)
            return (503, null);

        return (201, new { name = validated.Value.Name, nodes = instances.Count, created_unix = createdUnix });
    }
}
