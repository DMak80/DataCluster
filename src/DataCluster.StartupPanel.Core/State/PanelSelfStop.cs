using DataCluster.StartupPanel.Core.Docker;
namespace DataCluster.StartupPanel.Core.State;

/// <summary>Self-stop панели (arch/startup-panel/03-startup-process.md §5):
/// имя/hostname своего контейнера из окружения, останов через фасад.
/// Ответ API уходит ДО самостопа — Stop() вызывается после отправки ответа.
/// Запуск не в контейнере — ошибка без действий.</summary>
public sealed class PanelSelfStop
{
    // Признак контейнерного запуска: имя своего контейнера панель берёт из
    // hostname контейнера (compose задаёт container_name: startup-panel).
    private const string HostnameEnv = "HOSTNAME";

    private readonly IStartupDocker _docker;
    private readonly Func<string> _containerName;

    // Провайдер имени своего контейнера — точка подмены в юнит-тестах
    // (дефолт: hostname процесса + признак контейнера /.dockerenv).
    public PanelSelfStop(IStartupDocker docker, Func<string>? containerName = null)
    {
        _docker = docker;
        _containerName = containerName ?? DefaultContainerName;
    }

    /// <summary>Доступен ли self-stop (запущено в контейнере docker).</summary>
    public bool IsAvailable => ContainerName().Length > 0;

    /// <summary>Остановить свой контейнер. Вне контейнера — ApplicationException
    /// («панель запущена вне docker»); docker-ошибка — пробрасывается наружу
    /// (панель продолжит работать, оператор увидит ошибку).</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        var name = ContainerName();
        if (name.Length == 0)
            throw new ApplicationException("Панель запущена вне docker — self-stop недоступен");

        // Грейс-период останова — канонический тик ScanIntervalSec (5 с);
        // нового численного бюджета self-stop не вводится.
        var result = await _docker.StopContainerAsync(
            name, StartupDefaults.LoopsScanIntervalSec, ct);
        if (!result.IsSuccess)
            throw result.Error!;
    }

    /// <summary>Имя своего контейнера: hostname процесса (в контейнере —
    /// имя контейнера при container_name) + признак контейнерного запуска
    /// /.dockerenv. Вне контейнера — пусто (hostname машины — не адресат).</summary>
    private static string DefaultContainerName()
    {
        var hostname = Environment.GetEnvironmentVariable(HostnameEnv);
        if (string.IsNullOrWhiteSpace(hostname) || !File.Exists("/.dockerenv"))
            return "";
        return hostname;
    }

    private string ContainerName() => _containerName();
}
