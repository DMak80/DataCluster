using DataCluster.Shared.Core;
using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Own-only зачистка контура (arch/startup-panel/03-startup-process.md §4):
/// контейнеры `etcd-seed` с меткой своего прогона в сети контура, managed-узлы
/// `etcd-node-&lt;i&gt;-&lt;n&gt;` своего &lt;i&gt; в сети контура, `adminpanel-&lt;i&gt;`,
/// их точные тома и сеть. Идемпотентно (404 = успех); &lt;i&gt; передаётся
/// оркестратором либо определяется из имени managed-узла в сети контура.
/// При неоднозначности/отсутствии &lt;i&gt; и отсутствии метки своего seed
/// ничего не удаляется (fail-closed). Чужое не трогается.</summary>
public sealed class ContourCleanup(IStartupDocker docker)
{
    public const string SeedPrefix = "etcd-seed";
    public const string ManagedPrefix = "etcd-node-";
    /// <summary>Метка уникальности прогона на контейнере `etcd-seed` (владелец — панель старта).</summary>
    public const string OwnSeedRunLabel = "dc.startup.seed-run";

    /// <summary>Полная зачистка: контейнеры → тома → сеть (последовательность:
    /// сеть не может удалиться с активными endpoints). &lt;i&gt; и `ownSeedRunId`
    /// задают признаки именно этого прогона; без них зачистка не выполняется.</summary>
    public async Task RunAsync(
        string network, CancellationToken ct, string? installationId = null, string? ownSeedRunId = null)
    {
        var ownId = installationId is not null
            ? (ContourServiceName.TryInstallationId($"etcd-node-{installationId}", "etcd-node", out _)
                ? installationId
                : null)
            : await DiscoverInstallationIdAsync(network, ct, all: ownSeedRunId is { Length: > 0 });
        if (ownId is null && string.IsNullOrEmpty(ownSeedRunId))
            return;

        // 1) Контейнеры (force — останов и удаление одним вызовом; 404 = успех).
        if (ownId is not null)
        {
            var containers = await docker.ListContainersAsync(ManagedPrefix, all: true, ct);
            if (!containers.IsSuccess)
                throw containers.Error!;
            foreach (var container in containers.Value)
            {
                if (!container.Names.Any(name => ManagedNodeName.Matches(name, ownId)))
                    continue;
                if (!await InOwnNetworkAsync(container.Id, network, ct))
                    continue;
                (await docker.RemoveContainerAsync(container.Id, force: true, ct)).Throw();
            }
        }

        // Seed удаляется ТОЛЬКО по метке своего прогона + точному имени + сети
        // (даже при общей сети с другим контуром чужой seed не трогается).
        var ownSeedFound = false;
        if (ownSeedRunId is { Length: > 0 })
        {
            var seedContainers = await docker.ListContainersAsync(SeedPrefix, all: true, ct);
            if (!seedContainers.IsSuccess)
                throw seedContainers.Error!;
            foreach (var container in seedContainers.Value)
            {
                if (!container.Names.Any(name => string.Equals(name.TrimStart('/'), SeedSpecBuilder.SeedName, StringComparison.Ordinal)))
                    continue;
                if (container.Labels is null
                    || !container.Labels.TryGetValue(OwnSeedRunLabel, out var run)
                    || !string.Equals(run, ownSeedRunId, StringComparison.Ordinal))
                    continue;
                if (!await InOwnNetworkAsync(container.Id, network, ct))
                    continue;
                ownSeedFound = true;
                (await docker.RemoveContainerAsync(container.Id, force: true, ct)).Throw();
            }
        }

        // adminpanel-<i> — точное имя управляемого сервиса, не префикс (own-only).
        if (ownId is not null)
        {
            var panelName = AdminPanelSpecBuilder.Name(ownId);
            var panelInspect = await docker.InspectContainerAsync(panelName, ct);
            if (!panelInspect.IsSuccess)
            {
                if (panelInspect.Error is not DockerHttpException { StatusCode: 404 })
                    throw panelInspect.Error!;
            }
            else if (panelInspect.Value.Networks?.Contains(network) == true)
            {
                (await docker.RemoveContainerAsync(panelName, force: true, ct)).Throw();
            }
        }

        // 2) Тома managed-узлов своего <i> и точные тома своего seed'а.
        if (ownId is not null)
        {
            var volumes = await docker.ListVolumesAsync(ManagedPrefix, ct);
            if (!volumes.IsSuccess)
                throw volumes.Error!;
            foreach (var volume in volumes.Value)
            {
                if (!IsOwnManagedVolume(volume, ownId))
                    continue;
                (await docker.DeleteVolumeAsync(volume, ct)).Throw();
            }
        }
        if (ownSeedFound)
        {
            foreach (var seedVolume in new[] { SeedSpecBuilder.SeedDataVolume, SeedSpecBuilder.SeedSnapshotsVolume })
            {
                var seedVolumes = await docker.ListVolumesAsync(seedVolume, ct);
                if (!seedVolumes.IsSuccess)
                    throw seedVolumes.Error!;
                foreach (var volume in seedVolumes.Value)
                    if (string.Equals(volume, seedVolume, StringComparison.Ordinal))
                        (await docker.DeleteVolumeAsync(volume, ct)).Throw();
            }
        }

        // 3) Сеть контура — только если удалён свой объект (managed или свой seed).
        if (ownId is not null || ownSeedFound)
            (await docker.DeleteNetworkAsync(network, ct)).Throw();
    }

    private async Task<string?> DiscoverInstallationIdAsync(string network, CancellationToken ct, bool all)
    {
        string? found = null;
        var containers = await docker.ListContainersAsync(ManagedPrefix, all: all, ct);
        if (!containers.IsSuccess)
            throw containers.Error!;
        foreach (var container in containers.Value)
        {
            string? id = null;
            foreach (var name in container.Names)
                if (ManagedNodeName.TryInstallationId(name, out var candidate))
                {
                    id = candidate;
                    break;
                }
            if (id is null || !await InOwnNetworkAsync(container.Id, network, ct))
                continue;
            // Два разных <i> в одной сети — неоднозначность: fail-closed.
            if (found is not null && !string.Equals(found, id, StringComparison.Ordinal))
                return null;
            found = id;
        }
        return found;
    }

    private async Task<bool> InOwnNetworkAsync(string id, string network, CancellationToken ct)
    {
        var inspect = await docker.InspectContainerAsync(id, ct);
        if (!inspect.IsSuccess)
        {
            if (inspect.Error is DockerHttpException { StatusCode: 404 })
                return false; // контейнер исчез между листингом и инспектом
            throw inspect.Error!;
        }
        return inspect.Value.Networks?.Contains(network) == true;
    }

    // <name>-data / <name>-snapshots, где <name> = etcd-node-<i>-<n> своего <i>.
    private static bool IsOwnManagedVolume(string volume, string installationId)
    {
        var baseName = volume.EndsWith("-data", StringComparison.Ordinal)
            ? volume[..^5]
            : volume.EndsWith("-snapshots", StringComparison.Ordinal) ? volume[..^10] : null;
        return baseName is not null && ManagedNodeName.Matches(baseName, installationId);
    }
}
