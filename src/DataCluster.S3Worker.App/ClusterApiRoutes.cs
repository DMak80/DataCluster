using System.Text.Json;
using DataCluster.S3Worker.Core;
using Microsoft.Extensions.Configuration;

namespace DataCluster.S3Worker.App;

// Ответ прикладного маршрута: код + опциональное JSON-тело.
public sealed record ApiResponse(int StatusCode, object? Body = null)
{
    public IResult ToResult() => Body is null
        ? Results.StatusCode(StatusCode)
        : Results.Json(Body, new JsonSerializerOptions(JsonSerializerDefaults.Web), statusCode: StatusCode);
}

// Прикладные маршруты этапов 9 и 11 (arch/s3worker/07-api.md §1, §3).
// Авторизация по CN `adminpanel` выполняется AdminPanelCnMiddleware до вызова
// обработчиков; все чтения/записи домена — только через канал 3 (SettingsRepository).
public static class ClusterApiRoutes
{
    private const int DenylistRmwAttempts = 3;
    private const int ResourcesRmwAttempts = 3;

    // Источник дефолтов — настройка приложения S3Worker:DefaultResources
    // (arch/s3worker/07-api.md §1/§3); в коде константы дефолтов нет.

    public static ValueTask<ApiResponse> CreateAsync(
        CreateClusterRequest? request,
        SettingsRepository repo,
        (string AccessKey, string SecretKey) specialPair,
        CancellationToken ct = default)
        => CreateCoreAsync(request, repo, specialPair, null, ct);

    internal static async ValueTask<ApiResponse> CreateCoreAsync(
        CreateClusterRequest? request,
        SettingsRepository repo,
        (string AccessKey, string SecretKey) specialPair,
        TimeProvider? time,
        CancellationToken ct)
    {
        var (status, body) = await SeedDemo.CreateClusterAsync(request, repo, specialPair, time, ct);
        return new ApiResponse(status, body);
    }

    public static async ValueTask<ApiResponse> DeleteAsync(
        string cluster, SettingsRepository repo, CancellationToken ct = default)
    {
        if (!DomainValidation.IsValidName(cluster))
            return new ApiResponse(StatusCodes.Status404NotFound);

        var key = $"/s3/clusters/{cluster}/config";
        var item = await repo.ReadModRevisionAsync(key, ct);
        if (!item.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        if (item.Value is null || item.Value.ModRevision == 0)
            return new ApiResponse(StatusCodes.Status404NotFound);

        ClusterConfig config;
        try
        {
            var parsed = DomainValidation.TryParseConfig(DomainJson.Decode(item.Value.ValueB64));
            if (!parsed.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            config = parsed.Value;
        }
        catch (FormatException)
        {
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        }

        if (config.State == ClusterConfig.StateToRemove)
            return new ApiResponse(StatusCodes.Status204NoContent);

        // RMW по mod_revision: повторная сверка непосредственно перед записью,
        // проигрыш гонки — 503 (повторяемо следующей заявкой).
        var verified = await repo.ReadModRevisionAsync(key, ct);
        if (!verified.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        if (verified.Value is null || verified.Value.ModRevision != item.Value.ModRevision)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);

        var updated = config with { State = ClusterConfig.StateToRemove };
        var written = await repo.WriteObjectsAsync([(key, updated)], ct);
        if (!written.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);

        return new ApiResponse(StatusCodes.Status202Accepted, new { name = cluster, state = updated.State });
    }

    public static async ValueTask<ApiResponse> SeedDemoAsync(
        IConfiguration cfg, SettingsRepository repo, CancellationToken ct = default)
    {
        if (!cfg.GetValue<bool>("S3Worker:Api:EnableSeedEndpoint"))
            return new ApiResponse(StatusCodes.Status404NotFound);

        var (result, created) = await SeedDemo.RunAsync(repo, ct);
        if (result is null)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        return new ApiResponse(created ? StatusCodes.Status201Created : StatusCodes.Status200OK, result);
    }

    // POST /api/s3/clusters/{c}/nodes: заявка инстанса с заданным именем
    // (arch/s3worker/07-api.md §1, §3). Одна батч-запись через канал 3.
    public static async ValueTask<ApiResponse> AddNodeAsync(
        string cluster, CreateInstanceRequest? request, SettingsRepository repo,
        CancellationToken ct = default, NodeResources? defaults = null)
    {
        var (state, error) = await ReadActiveAsync(cluster, repo, ct);
        if (error is not null)
            return error;
        if (request is null
            || !DomainValidation.IsValidName(request.Name)
            || !DomainValidation.IsValidPlacement(request.Placement)
            || !IsValidProvidedResources(request.Resources, defaults))
            return new ApiResponse(StatusCodes.Status400BadRequest);
        if (state.Nodes.Count >= DomainValidation.MaxInstances || state.Nodes.ContainsKey(request.Name))
            return new ApiResponse(StatusCodes.Status409Conflict);

        var prefix = $"/s3/clusters/{cluster}/nodes/{request.Name}/";
        var resources = MaterializeResources(request.Resources, null, defaults);
        var written = await repo.WriteObjectsAsync(
        [
            (prefix + "placement", request.Placement),
            (prefix + "resources", resources),
            (prefix + "state", ClusterConfig.StateNotInitialized),
        ], ct);
        if (!written.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        return new ApiResponse(StatusCodes.Status201Created,
            new { name = request.Name, state = ClusterConfig.StateNotInitialized });
    }

    // DELETE /api/s3/clusters/{c}/nodes/{n}: one-way маркер TO_REMOVE;
    // вывод последнего инстанса запрещён (arch/s3worker/07-api.md §1).
    public static async ValueTask<ApiResponse> RemoveNodeAsync(
        string cluster, string node, SettingsRepository repo, CancellationToken ct = default)
    {
        if (!DomainValidation.IsValidName(node))
            return new ApiResponse(StatusCodes.Status404NotFound);
        var (state, error) = await ReadActiveAsync(cluster, repo, ct);
        if (error is not null)
            return error;
        if (!state.Nodes.TryGetValue(node, out var current)
            || current.StateItem is null || current.StateItem.Version == 0)
            return new ApiResponse(StatusCodes.Status404NotFound);
        if (string.Equals(current.State, ClusterConfig.StateToRemove, StringComparison.Ordinal))
            return new ApiResponse(StatusCodes.Status204NoContent);
        if (state.Nodes.Count <= 1)
            return new ApiResponse(StatusCodes.Status409Conflict);

        var key = $"/s3/clusters/{cluster}/nodes/{node}/state";
        var verified = await repo.ReadModRevisionAsync(key, ct);
        if (!verified.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        if (verified.Value is null || verified.Value.ModRevision != current.StateItem.ModRevision)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);

        var written = await repo.WriteObjectsAsync([(key, ClusterConfig.StateToRemove)], ct);
        if (!written.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        return new ApiResponse(StatusCodes.Status202Accepted,
            new { name = node, state = ClusterConfig.StateToRemove });
    }

    // PUT /api/s3/clusters/{c}/nodes/{n}/resources: мутация cpu/mem/disk
    // (rolling-пересоздание надзором C, disk — декларация).
    public static async ValueTask<ApiResponse> UpdateResourcesAsync(
        string cluster, string node, NodeResources? resources, SettingsRepository repo,
        CancellationToken ct = default, NodeResources? defaults = null)
    {
        if (!DomainValidation.IsValidName(node))
            return new ApiResponse(StatusCodes.Status404NotFound);
        var (state, error) = await ReadActiveAsync(cluster, repo, ct);
        if (error is not null)
            return error;
        if (!state.Nodes.ContainsKey(node))
            return new ApiResponse(StatusCodes.Status404NotFound);

        // RMW по mod_revision: отсутствующие поля дополняются из текущего
        // значения узла в etcd, полный результат пишется в тот же ключ.
        var key = $"/s3/clusters/{cluster}/nodes/{node}/resources";
        for (var attempt = 0; attempt < ResourcesRmwAttempts; attempt++)
        {
            if (ct.IsCancellationRequested)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            var first = await repo.ReadModRevisionAsync(key, ct);
            if (!first.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            var (current, modRevision) = ParseResources(first.Value);
            if (modRevision is null)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);

            var full = MaterializeResources(resources, current, defaults);
            if (!DomainValidation.IsValidResources(full))
                return new ApiResponse(StatusCodes.Status400BadRequest);

            var verified = await repo.ReadModRevisionAsync(key, ct);
            if (!verified.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            var (_, freshMod) = ParseResources(verified.Value);
            if (freshMod is null || freshMod != modRevision)
                continue;

            var written = await repo.WriteObjectsAsync([(key, full)], ct);
            if (!written.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            return new ApiResponse(StatusCodes.Status200OK, new { name = node, resources = full });
        }
        return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
    }

    // PUT /api/s3/clusters/{c}/links: замена графа репликации целиком
    // (тело {"links":[{"a":…,"b":…}]}, валидация §3).
    public static async ValueTask<ApiResponse> PutLinksAsync(
        string cluster, LinksRequest? request, SettingsRepository repo, CancellationToken ct = default)
    {
        var (state, error) = await ReadActiveAsync(cluster, repo, ct);
        if (error is not null)
            return error;
        if (request?.Links is null || !DomainValidation.IsValidLinks(request.Links, state.Nodes.Keys.ToArray()))
            return new ApiResponse(StatusCodes.Status400BadRequest);

        var written = await repo.WriteObjectsAsync(
            [($"/s3/clusters/{cluster}/links", request.Links)], ct);
        if (!written.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        return new ApiResponse(StatusCodes.Status202Accepted,
            new { name = cluster, links = request.Links.Count });
    }

    // POST /api/s3/clusters/{c}/nodes/{n}/deny: добавление имени в denylist.
    public static ValueTask<ApiResponse> DenyAsync(
        string cluster, string node, SettingsRepository repo, CancellationToken ct = default)
        => UpdateDenylistAsync(cluster, node, add: true, repo, ct);

    // POST /api/s3/clusters/{c}/nodes/{n}/allow: удаление имени из denylist.
    public static ValueTask<ApiResponse> AllowAsync(
        string cluster, string node, SettingsRepository repo, CancellationToken ct = default)
        => UpdateDenylistAsync(cluster, node, add: false, repo, ct);

    // POST /api/s3/clusters/{c}/rotations: заявка rolling-ротации кредов
    // (put-if-absent под клэйм-проверкой; живая заявка → 200 без перезаписи).
    public static ValueTask<ApiResponse> RotateAsync(
        string cluster, SettingsRepository repo, CancellationToken ct = default)
        => CreateRequestStampAsync(
            $"/s3worker/rotations/{cluster}", cluster, repo,
            StatusCodes.Status200OK, StatusCodes.Status201Created, ct);

    // POST /api/s3/clusters/{c}/sync-probe: внеплановый зонд
    // (put-if-absent; живая заявка → 202 идемпотентно).
    public static ValueTask<ApiResponse> ProbeAsync(
        string cluster, SettingsRepository repo, CancellationToken ct = default)
        => CreateRequestStampAsync(
            $"/s3worker/probes/{cluster}", cluster, repo,
            StatusCodes.Status202Accepted, StatusCodes.Status202Accepted, ct);

    private static async ValueTask<ApiResponse> UpdateDenylistAsync(
        string cluster, string node, bool add, SettingsRepository repo, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(node))
            return new ApiResponse(StatusCodes.Status404NotFound);
        var (state, error) = await ReadActiveAsync(cluster, repo, ct);
        if (error is not null)
            return error;
        if (!state.Nodes.ContainsKey(node))
            return new ApiResponse(StatusCodes.Status404NotFound);

        // RMW по mod_revision с ограниченным ретраем: конкурентный deny/allow
        // не затирается, проигрыш гонки после исчерпания попыток — 503.
        var key = $"/s3/clusters/{cluster}/denylist";
        for (var attempt = 0; attempt < DenylistRmwAttempts; attempt++)
        {
            if (ct.IsCancellationRequested)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            var first = await repo.ReadModRevisionAsync(key, ct);
            if (!first.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);

            var (list, modRevision) = ParseDenylist(first.Value);
            if (list is null)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);

            var present = list.Contains(node, StringComparer.Ordinal);
            if (present == add)
                return new ApiResponse(StatusCodes.Status204NoContent);

            var updated = add
                ? [.. list, node]
                : list.Where(entry => !string.Equals(entry, node, StringComparison.Ordinal)).ToArray();

            var verified = await repo.ReadModRevisionAsync(key, ct);
            if (!verified.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            var (_, freshMod) = ParseDenylist(verified.Value);
            if (freshMod is null || freshMod != modRevision)
                continue;

            var written = await repo.WriteObjectsAsync([(key, updated)], ct);
            if (!written.IsSuccess)
                return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
            return new ApiResponse(StatusCodes.Status202Accepted, new { name = node, denylist = updated });
        }
        return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
    }

    private static (IReadOnlyList<string>? List, ulong? ModRevision) ParseDenylist(
        SettingsReadItem? item)
    {
        if (item is null || item.Version == 0)
            return ([], 0UL);
        string json;
        try
        {
            json = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException)
        {
            return (null, null);
        }
        var parsed = DomainValidation.TryParseDenylist(json);
        return parsed.IsSuccess ? (parsed.Value, item.ModRevision) : (null, null);
    }

    // Заявки /s3worker/rotations/<C> и /s3worker/probes/<C>:
    // чтение → проверка version==0 → запись → послезаписная сверка (без условной записи etcd).
    private static async ValueTask<ApiResponse> CreateRequestStampAsync(
        string key, string cluster, SettingsRepository repo,
        int alreadyStatus, int createdStatus, CancellationToken ct)
    {
        var (_, error) = await ReadActiveAsync(cluster, repo, ct);
        if (error is not null)
            return error;

        var existing = await repo.ReadModRevisionAsync(key, ct);
        if (!existing.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        if (existing.Value is not null && existing.Value.Version > 0)
            return new ApiResponse(alreadyStatus);

        var stamp = new RequestStamp(
            TimeProvider.System.GetUtcNow().ToUnixTimeSeconds(), "adminpanel");
        var written = await repo.WriteObjectsAsync([(key, stamp)], ct);
        if (!written.IsSuccess)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        var verified = await repo.ReadModRevisionAsync(key, ct);
        if (!verified.IsSuccess || verified.Value is null || verified.Value.Version == 0)
            return new ApiResponse(StatusCodes.Status503ServiceUnavailable);
        return new ApiResponse(createdStatus, stamp);
    }

    // Guard'ы читают актуальное состояние через канал 3, не снапшот панели.
    private static async ValueTask<(ClusterDomainState State, ApiResponse? Error)> ReadActiveAsync(
        string cluster, SettingsRepository repo, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return (new ClusterDomainState(), new ApiResponse(StatusCodes.Status404NotFound));
        var domain = await repo.ReadDomainAsync(cluster, ct);
        if (!domain.IsSuccess)
            return (new ClusterDomainState(), new ApiResponse(StatusCodes.Status503ServiceUnavailable));
        var state = domain.Value;
        if (state.ConfigItem is null || state.ConfigItem.Version == 0)
            return (state, new ApiResponse(StatusCodes.Status404NotFound));
        if (state.ConfigError is not null || state.Config is null)
            return (state, new ApiResponse(StatusCodes.Status503ServiceUnavailable));
        if (state.Config.State is not null)
            return (state, new ApiResponse(StatusCodes.Status409Conflict));
        return (state, null);
    }

    private static bool IsValidProvidedResources(NodeResources? partial, NodeResources? defaults)
        => DomainValidation.IsValidResources(MaterializeResources(partial, null, defaults));

    private static NodeResources MaterializeResources(
        NodeResources? partial, NodeResources? current, NodeResources? defaults)
        => new(
            Pick(partial?.Cpu, current?.Cpu, defaults?.Cpu),
            Pick(partial?.Mem, current?.Mem, defaults?.Mem),
            Pick(partial?.Disk, current?.Disk, defaults?.Disk));

    private static string Pick(string? partial, string? current, string? configured)
        => !string.IsNullOrEmpty(partial) ? partial
            : !string.IsNullOrEmpty(current) ? current
            : configured ?? string.Empty;

    private static (NodeResources? Resources, ulong? ModRevision) ParseResources(
        SettingsReadItem? item)
    {
        if (item is null || item.Version == 0)
            return (null, 0UL);
        string json;
        try
        {
            json = DomainJson.Decode(item.ValueB64);
        }
        catch (FormatException)
        {
            return (null, null);
        }
        var parsed = DomainValidation.TryParseResources(json);
        return parsed.IsSuccess ? (parsed.Value, item.ModRevision) : (null, null);
    }
}

// Пульс живости длинных S3-операций зонда (arch/s3worker/08-operability.md §3).
// WorkerLoopsHostedService и HealthState не меняются: пульс продлевает только
// давность последнего тика (loops-alive), восстанавливая уже записанные факты
// лидерства и heartbeat; при несопоставимой детали MarkFailure пульс — no-op,
// чтобы не подменить состояние здоровья.
internal static class SyncProbePulse
{
    private const string HeartbeatFailedDetail = "heartbeat failed";

    public static Action Create(HealthState health) => () =>
    {
        var snapshot = health.Snapshot();
        if (!snapshot.Sections.TryGetValue("leader", out var leader)
            || !Enum.TryParse<LeaderDecision>(leader.Detail, out var decision))
            return;
        if (!snapshot.Sections.TryGetValue("api-s3worker", out var api))
            return;
        var detail = api.Detail;
        if (detail is not null && !string.Equals(detail, HeartbeatFailedDetail, StringComparison.Ordinal))
            return;
        var heartbeatOk = detail is null;
        if ((api.Status == "OK") != (decision != LeaderDecision.Unavailable && heartbeatOk))
            return;
        health.MarkTick(decision, heartbeatOk);
    };
}
