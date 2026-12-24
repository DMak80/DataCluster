namespace DataCluster.EtcdNode.Core.Docker.Drivers;

/// <summary>Хост docker-топологии: имя + endpoint Engine API
/// (tcp://host:2375 | unix:///var/run/docker.sock).</summary>
public sealed record HostEndpoint(string Name, string Endpoint);

/// <summary>Спецификация managed-узла etcd (arch/etcdnode/04-placement.md): имя etcd-node-&lt;k&gt;,
/// host-публикаций нет — вся адресация имена сети контура; peer — имена сети контура.</summary>
public sealed record EtcdNodeSpec(
    int K,
    string Host,
    string Image,
    string[] Cmd,
    IReadOnlyDictionary<string, string> Env,
    string Network);

/// <summary>Факт узла: размещение/живость (arch/etcdnode/04-placement.md).</summary>
public sealed record EtcdNodeInspection(string? PlacedOn, bool Running);

// Управление managed-узлом etcd в обоих режимах (порт драйверов s3w —
// arch/etcdnode/README.md §2): объекты — контейнер/сервис etcd-node-<k> с томом данных
// etcd-node-<k>-data (/etcd-data) и томом слепков etcd-node-<k>-snapshots
// (/snapshots, кэш агента EtcdNode), label-пара etcdnode=member. Наружу
// публикаций нет (arch/etcdnode/04-placement.md): client/peer/API — имена
// сети контура. Идемпотентность: существующий объект сверяется по имени и
// не пересоздаётся (решение о сверке/замене — у процессов); 404 на удалении /
// 409 на создании — успех (движок).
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

    // Идемпотентно создать узел: том данных → контейнер/сервис.
    Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct);

    // Остановить и удалить узел (removeVolume=false — данные сохраняются).
    Task<Result> RemoveNodeAsync(int k, bool removeVolume, CancellationToken ct);

    // Инспекция размещения узла: null = docker-объекта нет — положительное
    // свидетельство смерти; ошибка инспекта → Failed — надзор не решает вслепую.
    Task<Result<EtcdNodeInspection?>> InspectNodeAsync(int k, CancellationToken ct);

    // Имена объектов узла (etcd-node-*: контейнеры/сервисы + тома
    // -data/-snapshots): сверка декларации + сироты.
    Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(CancellationToken ct);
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

    // Label-пара контейнеров etcdnode-домена (arch/etcdnode/04-placement.md: label "etcdnode").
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
                $"host {spec.Host} is not in the Docker:Hosts table (etcd node {spec.K})"));

        return await Result.FromAsync(async () =>
        {
            var name = NodeName(spec.K);
            var volumeName = VolumeName(spec.K);

            // Идемпотентность по ФАКТУ: существующий контейнер не пересоздаётся
            // (сверка/замена — у процессов); существующий, но НЕ запущенный —
            // доводится стартом.
            var existing = await engine.ListContainersAsync(name, all: true, ct);
            if (!existing.IsSuccess)
                throw existing.Error!;
            var existingContainer = existing.Value.FirstOrDefault(c => c.Names.Contains(name));
            if (existingContainer is not null)
            {
                if (!string.Equals(existingContainer.State, "running", StringComparison.OrdinalIgnoreCase))
                {
                    var startedExisting = await engine.StartContainerAsync(name, ct);
                    if (!startedExisting.IsSuccess)
                        throw startedExisting.Error!;
                }

                return;
            }

            // Том данных: кластерное состояние etcd переживает пересоздание узла;
            // том слепков — локальный кэш агента EtcdNode (/snapshots, сносится
            // вместе с узлом); label etcdnode=member — атрибуция листинга сирот.
            var volume = await engine.EnsureVolumeAsync(volumeName, LabelKey, LabelValue, ct);
            if (!volume.IsSuccess)
                throw volume.Error!;
            var snapshots = await engine.EnsureVolumeAsync(SnapshotsVolumeName(spec.K), LabelKey, LabelValue, ct);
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
                SnapshotsVolumeName: SnapshotsVolumeName(spec.K),
                SnapshotsVolumeDest: "/snapshots",
                Network: spec.Network,
                RestartPolicy: "no", // Docker restart-политика не ставится (06-node-supervision.md §5): null = unless-stopped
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

    public async Task<Result> RemoveNodeAsync(int k, bool removeVolume, CancellationToken ct)
    {
        return await Result.FromAsync(async () =>
        {
            var name = NodeName(k);
            foreach (var engine in _engines.Values)
            {
                // Узел один (имя уникально): убираем на том хосте, где объект
                // найден; у остальных — 404 = успех.
                var stopped = await engine.StopContainerAsync(name, timeoutSec: 10, ct);
                if (!stopped.IsSuccess)
                    throw stopped.Error!;
                var removed = await engine.RemoveContainerAsync(name, force: true, ct);
                if (!removed.IsSuccess)
                    throw removed.Error!;
            }

            if (!removeVolume)
                return;

            foreach (var engine in _engines.Values)
            {
                var volume = await engine.DeleteVolumeAsync(VolumeName(k), ct);
                if (!volume.IsSuccess)
                    throw volume.Error!;
                var snapshotsVolume = await engine.DeleteVolumeAsync(SnapshotsVolumeName(k), ct);
                if (!snapshotsVolume.IsSuccess)
                    throw snapshotsVolume.Error!;
            }
        });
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

    public async Task<Result<EtcdNodeInspection?>> InspectNodeAsync(int k, CancellationToken ct)
    {
        var name = NodeName(k);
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

    public async Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(CancellationToken ct)
    {
        return await Result<IReadOnlyList<string>>.FromAsync(async () =>
        {
            var names = new List<string>();
            var prefix = "etcd-node-";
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

    // Label-факт домена: label etcdnode=member присутствует и равен.
    internal static bool HasMemberLabel(IReadOnlyDictionary<string, string>? labels)
        => labels is not null
           && labels.TryGetValue(LabelKey, out var value)
           && string.Equals(value, LabelValue, StringComparison.Ordinal);

    internal static string NodeName(int k)
        => $"etcd-node-{k}";

    internal static string VolumeName(int k)
        => $"etcd-node-{k}-data";

    // Том локального кэша слепков узла (агент EtcdNode, arch/etcdnode/01-agent.md §1).
    internal static string SnapshotsVolumeName(int k)
        => $"etcd-node-{k}-snapshots";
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

            // Идемпотентность: 409 already-exists — успех (движок); сверка/замена —
            // решение процессов; label etcdnode=member — атрибуция. Том
            // слепков — второй EnsureVolume (кэш агента, /snapshots).
            var volume = await _engine.EnsureVolumeAsync(
                PlainEtcdNodeDriver.VolumeName(spec.K),
                PlainEtcdNodeDriver.LabelKey, PlainEtcdNodeDriver.LabelValue, ct);
            if (!volume.IsSuccess)
                throw volume.Error!;
            var snapshotsVolume = await _engine.EnsureVolumeAsync(
                PlainEtcdNodeDriver.SnapshotsVolumeName(spec.K),
                PlainEtcdNodeDriver.LabelKey, PlainEtcdNodeDriver.LabelValue, ct);
            if (!snapshotsVolume.IsSuccess)
                throw snapshotsVolume.Error!;

            var template = new ContainerSpec(
                spec.Image,
                [], // публикаций нет (arch/etcdnode/04-placement.md): адресация — имена сети
                PlainEtcdNodeDriver.NodeName(spec.K),
                Env: spec.Env,
                Cmd: spec.Cmd,
                VolumeName: PlainEtcdNodeDriver.VolumeName(spec.K),
                VolumeDest: "/etcd-data",
                SnapshotsVolumeName: PlainEtcdNodeDriver.SnapshotsVolumeName(spec.K),
                SnapshotsVolumeDest: "/snapshots",
                LabelKey: PlainEtcdNodeDriver.LabelKey,
                Label: PlainEtcdNodeDriver.LabelValue);
            var serviceSpec = new ServiceSpec(
                PlainEtcdNodeDriver.NodeName(spec.K),
                template,
                target.Id);

            var created = await _engine.CreateServiceAsync(serviceSpec, ct);
            if (!created.IsSuccess)
                throw created.Error!;
        });
    }

    public async Task<Result> RemoveNodeAsync(int k, bool removeVolume, CancellationToken ct)
    {
        var removed = await _engine.RemoveServiceAsync(PlainEtcdNodeDriver.NodeName(k), ct);
        if (!removed.IsSuccess)
            return removed;

        if (!removeVolume)
            return Result.Success();

        foreach (var engine in _nodeEngines.Values.Append(_engine))
        {
            var volume = await engine.DeleteVolumeAsync(PlainEtcdNodeDriver.VolumeName(k), ct);
            if (!volume.IsSuccess)
                return volume;
            var snapshotsVolume = await engine.DeleteVolumeAsync(PlainEtcdNodeDriver.SnapshotsVolumeName(k), ct);
            if (!snapshotsVolume.IsSuccess)
                return snapshotsVolume;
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
        // hostname = имени узла (ContainerSpec.Hostname = etcd-node-<k>).
        foreach (var candidate in containers.Value)
        {
            var inspect = await _engine.InspectContainerAsync(candidate.Id, ct);
            if (inspect.IsSuccess
                && string.Equals(inspect.Value.Hostname, nodeName, StringComparison.Ordinal))
                return await _engine.StopContainerAsync(candidate.Id, timeoutSec: 10, ct);
        }

        return Result.Failed(new ApplicationException(
            $"container {nodeName} not found on swarm manager (by name or hostname)"));
    }

    public async Task<Result<EtcdNodeInspection?>> InspectNodeAsync(int k, CancellationToken ct)
    {
        var name = PlainEtcdNodeDriver.NodeName(k);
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

    // Объекты узлов в swarm — СЕРВИСЫ + тома данных (префикс + label
    // etcdnode=member; имена детерминированы по k).
    public async Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(CancellationToken ct)
    {
        var services = await _engine.ListServiceRecordsAsync("etcd-node-", ct);
        if (!services.IsSuccess)
            return Result<IReadOnlyList<string>>.Failed(services.Error!);

        var names = new List<string>(services.Value
            .Where(svc => PlainEtcdNodeDriver.HasMemberLabel(svc.Labels))
            .Select(svc => svc.Name));
        // Тома узла (данные + слепки): листинг по префиксу на всех движках
        // (сирота-том может остаться на любой ноде).
        foreach (var engine in _nodeEngines.Values.Append(_engine))
        {
            var volumes = await engine.ListVolumesAsync("etcd-node-", ct);
            if (!volumes.IsSuccess)
                return Result<IReadOnlyList<string>>.Failed(volumes.Error!);
            names.AddRange(volumes.Value.Where(v => v.EndsWith("-data", StringComparison.Ordinal)
                || v.EndsWith("-snapshots", StringComparison.Ordinal)));
        }

        return Result<IReadOnlyList<string>>.Success(
            names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList());
    }
}
