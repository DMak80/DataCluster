using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Узкий фасад docker-операций панели (arch/startup-panel/01-module.md §3):
/// оркестратор работает ТОЛЬКО с фасадом — юнит-тесты фейкат фасад, а не весь
/// IDockerEngine; docker-семантика (идемпотентность 404/409, Engine API v1.44)
/// остаётся в Shared.Docker.</summary>
public interface IStartupDocker : IAsyncDisposable
{
    /// <summary>Проверка доступности демона.</summary>
    Task<Result> PingAsync(CancellationToken ct);

    /// <summary>Версия и архитектура сервера docker (GET /version).</summary>
    Task<Result<DockerServerVersion>> GetServerVersionAsync(CancellationToken ct);

    /// <summary>Имя docker-хоста из GET /info (панель: SAN серта adminpanel).</summary>
    Task<Result<DockerHostInfo>> GetHostInfoAsync(CancellationToken ct);

    /// <summary>Наличие образа на демоне (404 = false).</summary>
    Task<Result<bool>> ImageExistsAsync(string image, CancellationToken ct);

    /// <summary>Ensure сети контура (409 «already exists» = успех).</summary>
    Task<Result> EnsureNetworkAsync(string name, CancellationToken ct);

    /// <summary>Существование сети по точному имени (404 = false).</summary>
    Task<Result<bool>> NetworkExistsAsync(string name, CancellationToken ct);

    /// <summary>Удалить сеть (404 = успех).</summary>
    Task<Result> DeleteNetworkAsync(string name, CancellationToken ct);

    /// <summary>Контейнеры по префиксу имени.</summary>
    Task<Result<IReadOnlyList<DockerContainer>>> ListContainersAsync(
        string namePrefix, bool all, CancellationToken ct);

    /// <summary>Инспект контейнера (сети, состояние, exit-код).</summary>
    Task<Result<DockerContainerInspect>> InspectContainerAsync(string id, CancellationToken ct);

    /// <summary>Создать контейнер по спеке.</summary>
    Task<Result> CreateContainerAsync(ContainerSpec spec, string name, CancellationToken ct);

    /// <summary>Старт контейнера (304 = успех).</summary>
    Task<Result> StartContainerAsync(string idOrName, CancellationToken ct);

    /// <summary>Штатный останов контейнера.</summary>
    Task<Result> StopContainerAsync(string idOrName, int timeoutSec, CancellationToken ct);

    /// <summary>Удалить контейнер (404 = успех).</summary>
    Task<Result> RemoveContainerAsync(string idOrName, bool force, CancellationToken ct);

    /// <summary>Тома по префиксу имени.</summary>
    Task<Result<IReadOnlyList<string>>> ListVolumesAsync(string namePrefix, CancellationToken ct);

    /// <summary>Ensure тома (409 = успех).</summary>
    Task<Result> EnsureVolumeAsync(string name, CancellationToken ct);

    /// <summary>Удалить том (404 = успех).</summary>
    Task<Result> DeleteVolumeAsync(string name, CancellationToken ct);
}
