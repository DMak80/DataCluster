using System.Text.Json.Serialization;
using DataCluster.Shared.Core;
using DataCluster.StartupPanel.Core.Docker;
using DataCluster.Shared.Core.Docker;

namespace DataCluster.StartupPanel.Core.Images;

/// <summary>Происхождение образа в списке панели (arch/startup-panel/02-api.md §2.2):
/// local — образ локальной сборки проекта (в registry не кладётся).</summary>
public static class ImageOrigins
{
    public const string Local = "local";
}

/// <summary>Образ списка панели: имя + происхождение.</summary>
public sealed record SystemImage(string Image, string Origin);

/// <summary>Список образов, проверяемых панелью: контурный образ узла и
/// образ adminpanel (arch/startup-panel/02-api.md §2.2).</summary>
public static class SystemImageList
{
    public static IReadOnlyList<SystemImage> Images =>
    [
        new(BranchImageName.For("datacluster/etcdnode"), ImageOrigins.Local),
        new(BranchImageName.For("datacluster/adminpanel"), ImageOrigins.Local),
    ];
}

/// <summary>Итог проверки одного образа: present=false без error — образа нет
/// (404); error — сбой проверки (демон недоступен и т.п.).</summary>
public sealed record ImageCheckResult(
    string Image, string Origin, bool Present,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error);

/// <summary>Проверка наличия образов на docker-хосте через фасад
/// (IDockerEngine.ImageExistsAsync, arch/startup-panel/02-api.md §2) — тот же
/// docker-факт, что у шага docker-check (03-startup-process.md §3).</summary>
public sealed class ImageChecker(IStartupDocker docker)
{
    public async Task<ImageCheckResult> CheckAsync(SystemImage image, CancellationToken ct)
    {
        var result = await docker.ImageExistsAsync(image.Image, ct);
        return result.IsSuccess
            ? new ImageCheckResult(image.Image, image.Origin, result.Value, null)
            : new ImageCheckResult(image.Image, image.Origin, false, result.Error!.Message);
    }

    /// <summary>Проверить весь список (порядок результата — порядок списка).</summary>
    public Task<ImageCheckResult[]> CheckAllAsync(CancellationToken ct)
        => Task.WhenAll(SystemImageList.Images.Select(image => CheckAsync(image, ct)));
}
