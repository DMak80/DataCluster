using System.Text.Json.Serialization;

using DataCluster.StartupPanel.Core.Images;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Итог проверки docker-подключения (arch/startup-panel/02-api.md §2.2):
/// ok=false — демон недоступен по указанному подключению (error — причина);
/// при ok=true — version/architecture сервера docker (GET /version).</summary>
public sealed record DockerCheckOutcome(
    bool Ok,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Architecture);

/// <summary>Полный результат `POST /api/check`: docker-соединение + образ узла контура.</summary>
public sealed record DockerCheckResult(DockerCheckOutcome Docker, IReadOnlyList<ImageCheckResult> Images);

/// <summary>Проверка docker-соединения и образа по параметрам подключения
/// (arch/startup-panel/02-api.md §2.2): ping демона, версия/архитектура сервера
/// (GET /version), затем наличие образа узла. Тот же механизм использует шаг
/// `docker-check` Старта (arch/startup-panel/03-startup-process.md §3).</summary>
public static class DockerCheckRunner
{
    public static async Task<DockerCheckResult> RunAsync(IStartupDocker docker, CancellationToken ct)
    {
        var ping = await docker.PingAsync(ct);
        if (!ping.IsSuccess)
            return new DockerCheckResult(new DockerCheckOutcome(false, ping.Error!.Message, null, null), []);

        // Версия/архитектура — часть проверки соединения (заказчик: показать
        // server-версию и архитектуру); сбой чтения — ok=false с причиной.
        var version = await docker.GetServerVersionAsync(ct);
        if (!version.IsSuccess)
            return new DockerCheckResult(
                new DockerCheckOutcome(false, version.Error!.Message, null, null), []);

        var images = await new ImageChecker(docker).CheckAllAsync(ct);
        return new DockerCheckResult(
            new DockerCheckOutcome(true, null, version.Value.Version, version.Value.Architecture),
            images);
    }
}
