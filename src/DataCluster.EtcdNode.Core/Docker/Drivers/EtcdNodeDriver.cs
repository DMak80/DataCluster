using System.Globalization;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Docker;

namespace DataCluster.EtcdNode.Core.Docker.Drivers;

/// <summary>Хост docker-топологии: имя + endpoint Engine API
/// (tcp://host:2375 | unix:///var/run/docker.sock).</summary>
public sealed record HostEndpoint(string Name, string Endpoint);

/// <summary>Спецификация managed-узла etcd (arch/etcdnode/04-placement.md §2.1):
/// полное случайное имя &lt;name&gt; = etcd-node-&lt;i&gt;-&lt;n&gt;, host-публикаций нет —
/// вся адресация имена сети контура; peer — имена сети контура.</summary>
public sealed record EtcdNodeSpec(
    string Name,
    string Host,
    string Image,
    string[] Cmd,
    IReadOnlyDictionary<string, string> Env,
    string Network);

/// <summary>Факт узла: размещение/живость (arch/etcdnode/04-placement.md).</summary>
public sealed record EtcdNodeInspection(string? PlacedOn, bool Running);

// Управление managed-узлом etcd в обоих режимах (порт драйверов s3w —
// arch/etcdnode/README.md §2): объекты — контейнер/сервис <name> с томом данных
// <name>-data (/etcd-data) и томом слепков <name>-snapshots
// (/snapshots, кэш агента EtcdNode), label-пара etcdnode=member. Наружу
// публикаций нет (arch/etcdnode/04-placement.md): client/peer/API — имена
// сети контура. Полная замена члена: stopped/absent-контейнер НЕ
// стартуется и НЕ переиспользуется — MembershipProcess выводит старого члена
// и создаёт новый узел с новым случайным <name>, контейнером и томами;
// удаляются только тома с достоверной атрибуцией etcdnode=member.
// 404 на удалении / 409 на создании — успех (движок).
/// <summary>Явный self-stop контейнера своего узла: docker stop; идемпотентен
/// (304/404 — успех). Используется seed STOPPING (`d-seed-lifecycle`) и
/// операцией `POST /api/etcd/stop` (`h-node-stop`).</summary>
public interface IContainerSelfStop
{
    Task<Result> StopSelfAsync(string nodeName, CancellationToken ct);
}

public interface IEtcdNodeDriver : IContainerSelfStop
{
    // Имена узлов-кандидатов размещения: plain — конфигурация хостов;
    // swarm — ready-ноды по Hostname.
    Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct);

    // Создать НОВЫЙ узел для nodeName: running-контейнер — no-op, stopped — Failed
    // (замена только под новым случайным именем); существующие тома без метки
    // etcdnode=member не переиспользуются и не удаляются.
    Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct);

    // Остановить и удалить узел (removeVolume=false — данные сохраняются;
    // при true — удаляются только атрибутированные etcdnode=member тома).
    Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct);

    // Инспекция размещения узла: null = docker-объекта нет — положительное
    // свидетельство смерти; ошибка инспекта → Failed — надзор не решает вслепую.
    Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct);

    // Имена объектов узла (etcd-node-<i>-*: контейнеры/сервисы + тома
    // -data/-snapshots) своего installation ID: occupiedNames + сироты.
    Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct);

    // Идентификаторы <n> ТОЛЬКО активных/запущенных managed-объектов
    // своего installation ID (Plain: running-контейнеры; Swarm: сервисы с running-таском):
    // защита ключей /etcd/nodes/<n>/{state,placed_on} и /etcd/nodes/used/<name>
    // при очистке (arch/etcdnode/processes/a-membership.md A6).
    Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct);
}

// Plain-режим: контейнеры на перечисленных хостах, per-host Engine API.
// Сеть контура установки приходит в EtcdNodeSpec.Network (ключ поставки —
// воркер сеть не создаёт и не удаляет; арх. контур-сеть).
public sealed class PlainEtcdNodeDriver(
    IReadOnlyList<HostEndpoint> hosts,
    DockerEngineFactory factory) : IEtcdNodeDriver
{
    // Контейнерный порт client-грани etcd (пробы — по имени узла сети контура).
    public const int ClientPortConst = 2379;

    // Label-пара контейнеров и томов etcdnode-домена (атрибуция сирот/замены).
    internal const string LabelKey = "etcdnode";
    internal const string LabelValue = "member";

    private readonly Dictionary<string, IDockerEngine> _engines = hosts.ToDictionary(
        h => h.Name,
        h => factory.Create(h.Endpoint, hostAlias: h.Name));

    public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
        => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[hosts[0].Name]));

    public async Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
    {
        if (!_engines.TryGetValue(spec.Host, out var engine))
            return Result.Failed(new ApplicationException(
                $"host {spec.Host} is not in the Docker:Hosts table (etcd node {spec.Name})"));

        return await Result.FromAsync(async () =>
        {
            var name = NodeName(spec.Name);
            var volumeName = VolumeName(spec.Name);
            var snapshotsName = SnapshotsVolumeName(spec.Name);

            // Идемпотентность по ФАКТУ: running-контейнер — no-op; stopped/exited —
            // Failed (замену ведёт MembershipProcess под новым случайным
            // именем, без старта и переиспользования томов старого узла).
            var existing = await engine.ListContainersAsync(name, all: true, ct);
            if (!existing.IsSuccess)
                throw existing.Error!;
            var existingContainer = existing.Value.FirstOrDefault(c => c.Names.Contains(name));
            if (existingContainer is not null)
            {
                if (string.Equals(existingContainer.State, "running", StringComparison.OrdinalIgnoreCase))
                    return;
                throw new ApplicationException(
                    $"container {name} is not running — full replacement under a new name is required");
            }

            // Перед созданием проверить оба тома нового узла: 404 (Success(null)) —
            // тома нет; атрибутированный старому/умершему узлу — удалить и
            // создать заново; без метки etcdnode=member — Failed без удаления/переиспользования.
            var inspector = VolumeInspector(engine);
            if (!inspector.IsSuccess)
                throw inspector.Error!;
            var prepared = await PrepareVolumesAsync(engine, inspector.Value, [volumeName, snapshotsName], ct);
            if (!prepared.IsSuccess)
                throw prepared.Error!;

            var nodeLabels = WorkerAttribution.LabelsFor("etcdnode", name);
            Result volume, snapshots;
            if (engine is DockerEngine dockerEngine)
            {
                volume = await dockerEngine.EnsureVolumeAsync(volumeName, nodeLabels, ct);
                snapshots = await dockerEngine.EnsureVolumeAsync(snapshotsName, nodeLabels, ct);
            }
            else
            {
                volume = await engine.EnsureVolumeAsync(volumeName, LabelKey, LabelValue, ct);
                snapshots = await engine.EnsureVolumeAsync(snapshotsName, LabelKey, LabelValue, ct);
            }
            if (!volume.IsSuccess)
                throw volume.Error!;
            if (!snapshots.IsSuccess)
                throw snapshots.Error!;

            var containerSpec = new ContainerSpec(
                spec.Image,
                [], // публикаций нет (arch/etcdnode/04-placement.md): адресация — имена сети
                name,
                Env: spec.Env,
                Cmd: spec.Cmd,
                VolumeName: volumeName,
                VolumeDest: "/etcd-data",
                SnapshotsVolumeName: snapshotsName,
                SnapshotsVolumeDest: "/snapshots",
                Network: spec.Network,
                RestartPolicy: "no", // Docker restart-политика не ставится (06-node-supervision.md §5)
                Labels: nodeLabels,
                LabelKey: LabelKey,
                Label: LabelValue,
                Binds: ["/var/run/docker.sock:/var/run/docker.sock"]);

            var created = await engine.CreateContainerAsync(containerSpec, name, ct);
            if (!created.IsSuccess)
                throw created.Error!;
            var started = await engine.StartContainerAsync(name, ct);
            if (!started.IsSuccess)
                throw started.Error!;
        });
    }

    public async Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
    {
        var name = NodeName(nodeName);
        var fixedCandidates = new[] { VolumeName(nodeName), SnapshotsVolumeName(nodeName) };
        foreach (var engine in _engines.Values)
        {
            // Инспект ДО stop/remove: VolumeMounts снимается, пока контейнер
            // ещё есть (иначе атрибутированные дополнительные тома потеряются).
            var mounts = new List<string>();
            var inspect = await engine.InspectContainerAsync(name, ct);
            if (!inspect.IsSuccess)
            {
                if (inspect.Error is not DockerHttpException { StatusCode: 404 })
                    return Result.Failed(inspect.Error!);
            }
            else
            {
                mounts.AddRange(inspect.Value.VolumeMounts ?? []);
            }

            var stopped = await engine.StopContainerAsync(name, timeoutSec: 10, ct);
            if (!stopped.IsSuccess)
                return Result.Failed(stopped.Error!);
            var removed = await engine.RemoveContainerAsync(name, force: true, ct);
            if (!removed.IsSuccess)
                return Result.Failed(removed.Error!);

            if (!removeVolume)
                continue;

            var inspector = VolumeInspector(engine);
            if (!inspector.IsSuccess)
                return Result.Failed(inspector.Error!);
            var candidates = mounts.Concat(fixedCandidates).ToList();
            var volumes = await RemoveAttributedVolumesAsync(engine, inspector.Value, candidates, ct);
            if (!volumes.IsSuccess)
                return Result.Failed(volumes.Error!);
        }

        return Result.Success();
    }

    public async Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
    {
        Result last = Result.Success();
        foreach (var engine in _engines.Values)
        {
            var stopped = await engine.StopContainerAsync(nodeName, timeoutSec: 10, ct);
            if (stopped.IsSuccess)
                return stopped;
            last = stopped;
        }
        return last;
    }

    public async Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
    {
        var name = NodeName(nodeName);
        foreach (var (host, engine) in _engines)
        {
            var inspect = await engine.InspectContainerAsync(name, ct);
            if (!inspect.IsSuccess)
            {
                // 404 — контейнера на этом хосте нет; узел один: продолжаем
                // перебор хостов, у остальных движков — то же.
                if (inspect.Error is DataCluster.Shared.Docker.DockerHttpException { StatusCode: 404 })
                    continue;
                return Result<EtcdNodeInspection?>.Failed(inspect.Error!);
            }

            return Result<EtcdNodeInspection?>.Success(
                new EtcdNodeInspection(host, inspect.Value.Running == true));
        }

        return Result<EtcdNodeInspection?>.Success(null);
    }

    public async Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
    {
        return await Result<IReadOnlyList<string>>.FromAsync(async () =>
        {
            var names = new List<string>();
            var prefix = EtcdNodeName.Prefix
                + installationId.ToString("x4", CultureInfo.InvariantCulture) + "-";
            foreach (var engine in _engines.Values)
            {
                var containers = await engine.ListContainersAsync(prefix, all: true, ct);
                if (!containers.IsSuccess)
                    throw containers.Error!;
                // Точность перечисления: префикс + label etcdnode=member —
                // посторонний объект с подходящим именем не попадает в снос.
                names.AddRange(containers.Value
                    .Where(c => HasMemberLabel(c.Labels))
                    .SelectMany(c => c.Names)
                    .Where(n => n.StartsWith(prefix, StringComparison.Ordinal)));
            }

            // Тома узла (данные + слепки): листинг по префиксу; том нод-локален,
            // сирота-том может остаться на ЛЮБОМ хосте — объединение листингов всех движков.
            foreach (var engine in _engines.Values)
            {
                var volumes = await engine.ListVolumesAsync(prefix, ct);
                if (!volumes.IsSuccess)
                    throw volumes.Error!;
                names.AddRange(volumes.Value.Where(v => v.EndsWith("-data", StringComparison.Ordinal)
                    || v.EndsWith("-snapshots", StringComparison.Ordinal)));
            }

            return (IReadOnlyList<string>)names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        });
    }

    // Только running-контейнеры своего installation ID с меткой etcdnode=member
    // (all: false — stopped/exited и одни тома не защищают ключи); <n> из полного имени.
    public async Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
    {
        return await Result<IReadOnlyList<string>>.FromAsync(async () =>
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var prefix = EtcdNodeName.Prefix
                + installationId.ToString("x4", CultureInfo.InvariantCulture) + "-";
            foreach (var engine in _engines.Values)
            {
                var containers = await engine.ListContainersAsync(prefix, all: false, ct);
                if (!containers.IsSuccess)
                    throw containers.Error!;
                foreach (var c in containers.Value)
                {
                    if (!HasMemberLabel(c.Labels)) continue;
                    foreach (var name in c.Names)
                        if (name.StartsWith(prefix, StringComparison.Ordinal)
                            && EtcdNodeName.TryParse(name, out var parts)
                            && parts.InstallationId == installationId)
                            ids.Add(parts.NodeId.ToString("x16", CultureInfo.InvariantCulture));
                }
            }

            return (IReadOnlyList<string>)ids.OrderBy(n => n, StringComparer.Ordinal).ToList();
        });
    }

    // Label-факт домена: label etcdnode=member присутствует и равен.
    internal static bool HasMemberLabel(IReadOnlyDictionary<string, string>? labels)
        => labels is not null
           && labels.TryGetValue(LabelKey, out var value)
           && string.Equals(value, LabelValue, StringComparison.Ordinal);

    // Инспектор меток томов движка (явный cast: без него — Failed без удаления/
    // переиспользования тома).
    internal static Result<IDockerVolumeInspector> VolumeInspector(IDockerEngine engine)
        => engine is IDockerVolumeInspector inspector
            ? Result<IDockerVolumeInspector>.Success(inspector)
            : Result<IDockerVolumeInspector>.Failed(
                new ApplicationException("engine does not support volume labels"));

    // Перед созданием нового узла: Success(null) — тома нет; атрибутированный
    // etcdnode=member (от умершего managed-контейнера) — удалить и создать
    // заново; существующий без метки — Failed без удаления/переиспользования.
    internal static async Task<Result> PrepareVolumesAsync(
        IDockerEngine engine, IDockerVolumeInspector inspector,
        IReadOnlyList<string> names, CancellationToken ct)
    {
        foreach (var name in names)
        {
            var labels = await inspector.GetVolumeLabelsAsync(name, ct);
            if (!labels.IsSuccess)
                return Result.Failed(labels.Error!);
            if (labels.Value is null)
                continue; // 404 — тома нет
            if (!HasMemberLabel(labels.Value))
                return Result.Failed(new ApplicationException(
                    $"volume {name} exists without {LabelKey}={LabelValue} label — refusing to reuse or delete"));
            var deleted = await engine.DeleteVolumeAsync(name, ct);
            if (!deleted.IsSuccess)
                return Result.Failed(deleted.Error!);
        }

        return Result.Success();
    }

    // Предикат атрибуции при удалении: только существующий том (не null —
    // 404 отличается от тома без меток) из кандидатов с etcdnode=member.
    internal static async Task<Result> RemoveAttributedVolumesAsync(
        IDockerEngine engine, IDockerVolumeInspector inspector,
        IReadOnlyCollection<string> candidates, CancellationToken ct)
    {
        foreach (var name in candidates.Distinct().OrderBy(n => n, StringComparer.Ordinal))
        {
            var labels = await inspector.GetVolumeLabelsAsync(name, ct);
            if (!labels.IsSuccess)
                return Result.Failed(labels.Error!);
            if (labels.Value is null || !HasMemberLabel(labels.Value))
                continue;
            var deleted = await engine.DeleteVolumeAsync(name, ct);
            if (!deleted.IsSuccess)
                return Result.Failed(deleted.Error!);
        }

        return Result.Success();
    }

    internal static string NodeName(string name)
        => name;

    internal static string VolumeName(string name)
        => $"{name}-data";

    // Том локального кэша слепков узла (агент EtcdNode, arch/etcdnode/01-agent.md §1).
    internal static string SnapshotsVolumeName(string name)
        => $"{name}-snapshots";
}

// Swarm-режим: сервисы через manager endpoint, replicas=1, constraint
// node.id==<id> (порт SwarmClusterDriver s3w). hosts — endpoint'ы Engine API
// swarm-нод (по имени ноды размещения): том данных нод-локален — снос тома
// идёт по таблице + manager.
public sealed class SwarmEtcdNodeDriver(
    string managerEndpoint,
    DockerEngineFactory factory,
    IReadOnlyList<HostEndpoint>? hosts) : IEtcdNodeDriver
{
    private readonly IDockerEngine _engine = factory.Create(managerEndpoint, hostAlias: null);

    // Engines нод из таблицы (по имени ноды размещения — как EnsureNodeAsync
    // матчит spec.Host по Hostname ноды).
    private readonly Dictionary<string, IDockerEngine> _nodeEngines = (hosts ?? [])
        .ToDictionary(h => h.Name, h => factory.Create(h.Endpoint, hostAlias: h.Name));

    public async Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
    {
        return await Result<IReadOnlyList<string>>.FromAsync(async () =>
        {
            var nodes = await _engine.ListNodesAsync(ct);
            if (!nodes.IsSuccess)
                throw nodes.Error!;
            return (IReadOnlyList<string>)nodes.Value
                .Where(n => n.State == "ready") // недоступные swarm-ноды не участвуют в placement
                .Select(n => n.Hostname)
                .ToList();
        });
    }

    public async Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
    {
        return await Result.FromAsync(async () =>
        {
            // constraint: node.id==<id>, id ищем по Hostname==spec.Host.
            var nodes = await _engine.ListNodesAsync(ct);
            if (!nodes.IsSuccess)
                throw nodes.Error!;
            var target = nodes.Value.FirstOrDefault(n => n.Hostname == spec.Host);
            if (target is null)
                throw new ApplicationException($"swarm node with Hostname={spec.Host} not found");

            var name = PlainEtcdNodeDriver.NodeName(spec.Name);
            var dataName = PlainEtcdNodeDriver.VolumeName(spec.Name);
            var snapshotsName = PlainEtcdNodeDriver.SnapshotsVolumeName(spec.Name);

            // Существующий сервис (running или stopped) — Failed без создания
            // сервиса/томов: замена всегда под новым случайным именем.
            var services = await _engine.ListServicesAsync(name, ct);
            if (!services.IsSuccess)
                throw services.Error!;
            if (services.Value.Contains(name, StringComparer.Ordinal))
                throw new ApplicationException(
                    $"swarm service {name} already exists — full replacement under a new name is required");

            var volumeEngines = _nodeEngines.TryGetValue(spec.Host, out var nodeEngine)
                ? new[] { nodeEngine, _engine }
                : new[] { _engine };
            foreach (var ve in volumeEngines.Distinct())
            {
                var inspector = PlainEtcdNodeDriver.VolumeInspector(ve);
                if (!inspector.IsSuccess)
                    throw inspector.Error!;
                var prepared = await PlainEtcdNodeDriver.PrepareVolumesAsync(
                    ve, inspector.Value, [dataName, snapshotsName], ct);
                if (!prepared.IsSuccess)
                    throw prepared.Error!;
            }

            // Том слепков — второй EnsureVolume (кэш агента, /snapshots).
            var nodeLabels = WorkerAttribution.LabelsFor("etcdnode", name);
            Result volume, snapshotsVolume;
            if (_engine is DockerEngine dockerEngine)
            {
                volume = await dockerEngine.EnsureVolumeAsync(dataName, nodeLabels, ct);
                snapshotsVolume = await dockerEngine.EnsureVolumeAsync(snapshotsName, nodeLabels, ct);
            }
            else
            {
                volume = await _engine.EnsureVolumeAsync(
                    dataName,
                    PlainEtcdNodeDriver.LabelKey, PlainEtcdNodeDriver.LabelValue, ct);
                snapshotsVolume = await _engine.EnsureVolumeAsync(
                    snapshotsName,
                    PlainEtcdNodeDriver.LabelKey, PlainEtcdNodeDriver.LabelValue, ct);
            }
            if (!volume.IsSuccess)
                throw volume.Error!;
            if (!snapshotsVolume.IsSuccess)
                throw snapshotsVolume.Error!;

            var template = new ContainerSpec(
                spec.Image,
                [], // публикаций нет (arch/etcdnode/04-placement.md): адресация — имена сети
                name,
                Env: spec.Env,
                Cmd: spec.Cmd,
                VolumeName: dataName,
                VolumeDest: "/etcd-data",
                SnapshotsVolumeName: snapshotsName,
                SnapshotsVolumeDest: "/snapshots",
                Labels: nodeLabels,
                LabelKey: PlainEtcdNodeDriver.LabelKey,
                Label: PlainEtcdNodeDriver.LabelValue);
            var serviceSpec = new ServiceSpec(name, template, target.Id);

            var created = await _engine.CreateServiceAsync(serviceSpec, ct);
            if (!created.IsSuccess)
                throw created.Error!;
        });
    }

    public async Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
    {
        var name = PlainEtcdNodeDriver.NodeName(nodeName);
        var mounts = new List<string>();

        // Mounts running-таска снимаются ДО RemoveServiceAsync (manager
        // ListTasksAsync → ContainerId/Host → инспект контейнера ноды).
        var tasks = await _engine.ListTasksAsync(name, ct);
        if (!tasks.IsSuccess)
            return Result.Failed(tasks.Error!);
        var running = tasks.Value.FirstOrDefault(t => t.State == "running" && t.ContainerId is { Length: > 0 });
        if (running is not null && running.Host is { } taskHost
            && running.ContainerId is { Length: > 0 } containerId
            && _nodeEngines.TryGetValue(taskHost, out var nodeEngine))
        {
            var inspect = await nodeEngine.InspectContainerAsync(containerId, ct);
            if (!inspect.IsSuccess)
            {
                if (inspect.Error is not DockerHttpException { StatusCode: 404 })
                    return Result.Failed(inspect.Error!);
            }
            else
            {
                mounts.AddRange(inspect.Value.VolumeMounts ?? []);
            }
        }

        var removed = await _engine.RemoveServiceAsync(name, ct);
        if (!removed.IsSuccess)
            return removed;

        if (!removeVolume)
            return Result.Success();

        var candidates = mounts.Concat([
            PlainEtcdNodeDriver.VolumeName(nodeName), PlainEtcdNodeDriver.SnapshotsVolumeName(nodeName)]).ToList();
        foreach (var engine in _nodeEngines.Values.Append(_engine))
        {
            var inspector = PlainEtcdNodeDriver.VolumeInspector(engine);
            if (!inspector.IsSuccess)
                return Result.Failed(inspector.Error!);
            var volumes = await PlainEtcdNodeDriver.RemoveAttributedVolumesAsync(engine, inspector.Value, candidates, ct);
            if (!volumes.IsSuccess)
                return Result.Failed(volumes.Error!);
        }

        return Result.Success();
    }

    public async Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
    {
        var containers = await _engine.ListContainersAsync(nodeName, all: true, ct);
        if (!containers.IsSuccess)
            return Result.Failed(containers.Error!);

        // Точное имя контейнера (seed/external, прежний контракт) — как раньше.
        if (containers.Value.Any(c => c.Names.Contains(nodeName, StringComparer.Ordinal)))
            return await _engine.StopContainerAsync(nodeName, timeoutSec: 10, ct);

        // Swarm-задача managed-узла: имя контейнера <сервис>.<слот>.<id>,
        // hostname = имени узла (ContainerSpec.Hostname = <name>).
        foreach (var candidate in containers.Value)
        {
            var inspect = await _engine.InspectContainerAsync(candidate.Id, ct);
            if (inspect.IsSuccess
                && string.Equals(inspect.Value.Hostname, nodeName, StringComparison.Ordinal))
                return await _engine.StopContainerAsync(candidate.Id, ct: ct, timeoutSec: 10);
        }

        return Result.Failed(new ApplicationException(
            $"container {nodeName} not found on swarm manager (by name or hostname)"));
    }

    public async Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
    {
        var name = PlainEtcdNodeDriver.NodeName(nodeName);
        // Факт узла — running-таск сервиса И его контейнер с ОДНОГО снимка:
        // размещение (Host таска) и ContainerId таска; manager и имя сервиса
        // контейнером не являются (имя контейнера таска — <сервис>.<слот>.<id>).
        var tasks = await _engine.ListTasksAsync(name, ct);
        if (!tasks.IsSuccess)
            return Result<EtcdNodeInspection?>.Failed(tasks.Error!);
        var running = tasks.Value.FirstOrDefault(t => t.State == "running" && t.ContainerId is { Length: > 0 });
        if (running is null || running.Host is not { } taskHost
            || !_nodeEngines.TryGetValue(taskHost, out var nodeEngine)
            || running.ContainerId is not { Length: > 0 } containerId)
            return Result<EtcdNodeInspection?>.Success(null); // running-таска/движка ноды нет — факта нет

        var inspect = await nodeEngine.InspectContainerAsync(containerId, ct);
        if (!inspect.IsSuccess)
        {
            // 404 — контейнера таска уже нет: положительное свидетельство смерти.
            if (inspect.Error is DataCluster.Shared.Docker.DockerHttpException { StatusCode: 404 })
                return Result<EtcdNodeInspection?>.Success(null);
            return Result<EtcdNodeInspection?>.Failed(inspect.Error!);
        }

        return Result<EtcdNodeInspection?>.Success(
            new EtcdNodeInspection(running.Host, inspect.Value.Running == true));
    }

    // Объекты узлов в swarm — СЕРВИСЫ + тома данных (префикс etcd-node-<i>- +
    // label etcdnode=member; проверка формата — вызывающими процессами).
    public async Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
    {
        var prefix = EtcdNodeName.Prefix
            + installationId.ToString("x4", CultureInfo.InvariantCulture) + "-";
        var services = await _engine.ListServiceRecordsAsync(prefix, ct);
        if (!services.IsSuccess)
            return Result<IReadOnlyList<string>>.Failed(services.Error!);

        var names = new List<string>(services.Value
            .Where(svc => PlainEtcdNodeDriver.HasMemberLabel(svc.Labels))
            .Select(svc => svc.Name));
        // Тома узла (данные + слепки): листинг по префиксу на всех движках
        // (сирота-том может остаться на любой ноде).
        foreach (var engine in _nodeEngines.Values.Append(_engine))
        {
            var volumes = await engine.ListVolumesAsync(prefix, ct);
            if (!volumes.IsSuccess)
                return Result<IReadOnlyList<string>>.Failed(volumes.Error!);
            names.AddRange(volumes.Value.Where(v => v.EndsWith("-data", StringComparison.Ordinal)
                || v.EndsWith("-snapshots", StringComparison.Ordinal)));
        }

        return Result<IReadOnlyList<string>>.Success(
            names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList());
    }

    // Только сервисы своего installation ID с меткой etcdnode=member и хотя бы
    // одним running-таском; <n> из имени сервиса. Чужой <i>, сервисы без
    // running-таска и тома не защищают ключи.
    public async Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
    {
        var prefix = EtcdNodeName.Prefix
            + installationId.ToString("x4", CultureInfo.InvariantCulture) + "-";
        var services = await _engine.ListServiceRecordsAsync(prefix, ct);
        if (!services.IsSuccess)
            return Result<IReadOnlyList<string>>.Failed(services.Error!);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var svc in services.Value)
        {
            if (!PlainEtcdNodeDriver.HasMemberLabel(svc.Labels)) continue;
            if (!EtcdNodeName.TryParse(svc.Name, out var parts)
                || parts.InstallationId != installationId) continue;
            var tasks = await _engine.ListTasksAsync(svc.Name, ct);
            if (!tasks.IsSuccess)
                return Result<IReadOnlyList<string>>.Failed(tasks.Error!);
            if (!tasks.Value.Any(t => t.State == "running")) continue;
            ids.Add(parts.NodeId.ToString("x16", CultureInfo.InvariantCulture));
        }

        return Result<IReadOnlyList<string>>.Success(
            ids.OrderBy(n => n, StringComparer.Ordinal).ToList());
    }
}
