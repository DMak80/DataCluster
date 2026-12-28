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

// Прикладные маршруты этапа 9 (arch/s3worker/07-api.md §1, §3).
// Авторизация по CN `adminpanel` выполняется AdminPanelCnMiddleware до вызова
// обработчиков; операции этапов 10–11 не зарегистрированы и остаются 404.
public static class ClusterApiRoutes
{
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
}
