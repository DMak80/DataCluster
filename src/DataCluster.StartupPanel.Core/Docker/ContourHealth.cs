using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Предикат здорового контура (arch/startup-panel/03-startup-process.md §1):
/// сеть существует, ровно N работающих managed-узлов, seed отсутствует,
/// adminpanel Running и docker-health healthy.</summary>
public sealed record ContourHealthResult(
    bool NetworkExists,
    int RunningNodes,
    bool SeedAbsent,
    bool PanelHealthy,
    Exception? PanelError = null)
;

public static class ContourHealth
{
    public static async Task<ContourHealthResult> CheckAsync(
        IStartupDocker docker,
        string network,
        int nodeCount,
        string installationId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(docker);

        var networkResult = await docker.NetworkExistsAsync(network, ct);
        if (!networkResult.IsSuccess)
            throw new ApplicationException($"проверка сети {network}: {networkResult.Error!.Message}");
        var networkExists = networkResult.Value;

        var nodesList = await docker.ListContainersAsync(
            ContourCleanup.ManagedPrefix, all: false, ct);
        if (!nodesList.IsSuccess)
            throw new ApplicationException($"проверка managed-узлов: {nodesList.Error!.Message}");
        var runningNodes = 0;
        foreach (var node in nodesList.Value)
        {
            var inspect = await docker.InspectContainerAsync(node.Id, ct);
            if (!inspect.IsSuccess)
                throw new ApplicationException($"проверка managed-узлов: {inspect.Error!.Message}");
            if (inspect.Value.Networks?.Contains(network) == true)
                runningNodes++;
        }

        var seedList = await docker.ListContainersAsync(
            ContourCleanup.SeedPrefix, all: true, ct);
        if (!seedList.IsSuccess)
            throw new ApplicationException($"проверка seed: {seedList.Error!.Message}");

        var panelInspect = await docker.InspectContainerAsync(
            AdminPanelSpecBuilder.Name(installationId), ct);
        bool panelHealthy = false;
        Exception? panelError = null;
        if (!panelInspect.IsSuccess)
        {
            if (panelInspect.Error is not DockerHttpException e || e.StatusCode != 404)
                panelError = panelInspect.Error;
            else
                panelHealthy = false;
        }
        else
        {
            panelHealthy = panelInspect.Value.Running == true
                && panelInspect.Value.HealthStatus == "healthy";
        }

        return new ContourHealthResult(
            networkExists,
            runningNodes,
            seedList.Value.Count == 0,
            panelHealthy,
            panelError);
    }
}
