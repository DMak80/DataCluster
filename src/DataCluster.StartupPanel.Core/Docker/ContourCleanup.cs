namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Own-only зачистка контура (arch/startup-panel/03-startup-process.md §4):
/// контейнеры etcd-seed/etcd-node-*, тома etcd-node-&lt;i&gt;-&lt;n&gt;-{data,snapshots} и
/// временные тома seed'а, сеть. Идемпотентно (404 = успех); «свои» — ТОЛЬКО по
/// префиксу компонента etcd-node- (формат — arch/etcdnode/04-placement.md §2.1),
/// чужое не трогается.</summary>
public sealed class ContourCleanup(IStartupDocker docker)
{
    public const string SeedPrefix = "etcd-seed";
    public const string ManagedPrefix = "etcd-node-";

    /// <summary>Полная зачистка: контейнеры → тома → сеть (последовательность:
    /// сеть не может удалиться с активными endpoints).</summary>
    public async Task RunAsync(string network, CancellationToken ct)
    {
        // 1) Контейнеры (force — останов и удаление одним вызовом; 404 = успех).
        var containers = await docker.ListContainersAsync(ManagedPrefix, all: true, ct);
        if (!containers.IsSuccess)
            throw containers.Error!;
        foreach (var container in containers.Value)
            foreach (var name in container.Names)
                (await docker.RemoveContainerAsync(name, force: true, ct)).Throw();

        var seedContainers = await docker.ListContainersAsync(SeedPrefix, all: true, ct);
        if (!seedContainers.IsSuccess)
            throw seedContainers.Error!;
        foreach (var container in seedContainers.Value)
            foreach (var name in container.Names)
                (await docker.RemoveContainerAsync(name, force: true, ct)).Throw();

        // adminpanel — точное имя управляемого сервиса, не префикс (own-only).
        (await docker.RemoveContainerAsync(AdminPanelSpecBuilder.Name, force: true, ct)).Throw();

        // 2) Тома managed-узлов и временные тома seed'а (точные префиксы).
        var volumes = await docker.ListVolumesAsync(ManagedPrefix, ct);
        if (!volumes.IsSuccess)
            throw volumes.Error!;
        foreach (var volume in volumes.Value)
            (await docker.DeleteVolumeAsync(volume, ct)).Throw();
        var seedVolumes = await docker.ListVolumesAsync(SeedPrefix, ct);
        if (!seedVolumes.IsSuccess)
            throw seedVolumes.Error!;
        foreach (var volume in seedVolumes.Value)
            (await docker.DeleteVolumeAsync(volume, ct)).Throw();

        // 3) Сеть контура (404 = успех).
        (await docker.DeleteNetworkAsync(network, ct)).Throw();
    }
}
