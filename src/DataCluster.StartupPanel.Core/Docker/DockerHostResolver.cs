using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Хост docker-подключения для серта adminpanel
/// (arch/startup-panel/04-tls-zip.md §1): unix — имя docker-хоста из GET /info;
/// tcp/ssh — хост endpoint'а (ssh уже без пользователя и порта).</summary>
public static class DockerHostResolver
{
    public static async Task<string> ResolveAsync(
        IStartupDocker docker,
        DockerSettings settings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(docker);
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ConnectionType == DockerConnectionType.Unix)
        {
            var info = await docker.GetHostInfoAsync(ct);
            if (!info.IsSuccess || string.IsNullOrWhiteSpace(info.Value.Name))
                throw new ApplicationException("не удалось получить имя docker-хоста");
            return info.Value.Name;
        }

        var endpoint = EndpointScheme.Parse(settings.Endpoint);
        return endpoint.Host;
    }
}
