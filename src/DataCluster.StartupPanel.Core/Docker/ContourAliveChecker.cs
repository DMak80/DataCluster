using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Живой docker-факт контура (arch/startup-panel/03-startup-process.md §6):
/// есть ли РАБОТАЮЩИЙ контейнер `etcd-node-&lt;i&gt;-&lt;n&gt;` с идентификатором
/// установки `<i>` в сети контура. Вызывается при каждом `GET /api/state`;</summary>
public static class ContourAliveChecker
{
    public static async Task<bool> CheckAsync(
        ContourIdentity identity,
        Func<DockerSettings, IStartupDocker>? dockerFactory = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        try
        {
            await using var docker = (dockerFactory ?? (settings => new ContourDocker(settings)))(identity.Docker);
            var prefix = $"etcd-node-{identity.InstallationId}-";
            var list = await docker.ListContainersAsync(prefix, all: false, ct);
            if (!list.IsSuccess)
                return false;

            foreach (var container in list.Value)
            {
                if (!container.Names.Any(name => ManagedNodeName.Matches(name, identity.InstallationId)))
                    continue;
                var inspect = await docker.InspectContainerAsync(container.Id, ct);
                if (inspect.IsSuccess && inspect.Value.Running == true
                    && inspect.Value.Networks?.Contains(identity.Network) == true)
                    return true;
            }

            return false;
        }
        catch
        {
            // docker недоступен или ошибка API — не утверждаем, что контур работает
            return false;
        }
    }
}
