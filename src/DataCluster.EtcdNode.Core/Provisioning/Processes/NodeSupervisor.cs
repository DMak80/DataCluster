using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Надзор managed-узлов (arch/etcdnode/06-node-supervision.md): health-пробы
/// клиентской грани (интервал HealthIntervalSec), трек ПЕРВОГО наблюдения
/// проблемы члена (health-молчание — метка для DetectDeadReplacement;
/// восстановление — сброс), state=UNREACHABLE при молчании свыше NodeDeadSec;
/// docker-инспект даёт положительный факт остановки/отсутствия контейнера;
/// полная замена выполняется MembershipProcess, supervisor только наблюдает
/// и ведёт orphan-cleanup (объекты etcd-node-* без члена в составе).
/// Слепая docker-проба — никаких действий и никаких фактов.</summary>
public sealed class NodeSupervisor(
    IEtcdGateway gateway,
    string[] endpoints,
    EtcdWorkJournal journal,
    IEtcdNodeDriver driver,
    ClaimStore claims,
    EtcdProvisioningOptions options,
    TimeProvider clock)
{
    // Метки ПЕРВОГО наблюдения проблемы (k → unix) и последней пробы.
    private readonly Dictionary<int, long> _problemSince = [];
    private readonly Dictionary<int, long> _lastProbed = [];

    /// <summary>Наблюдение: факты проблем для MembershipProcess + актуализация
    /// state-листов (RUNNING/UNREACHABLE). Пробы — не чаще HealthIntervalSec.
    /// Проба — исполненная итерация наблюдения: progress?.Mark() между узлами
    /// (серия drop-таймаутящихся проб не должна выглядеть зависанием цикла —
    /// инвариант поллинга долгих фаз, arch/etcdnode/08-operability.md §3).</summary>
    public async Task<Result<IReadOnlyList<ManagedDeadFact>>> ObserveAsync(
        IReadOnlyList<ManagedMember> managed,
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes,
        CancellationToken ct,
        DataCluster.Shared.Core.Hosting.ILoopProgress? progress = null)
    {
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var nodeByK = nodes.ToDictionary(n => n.K);
        var facts = new List<ManagedDeadFact>();
        foreach (var m in managed)
        {
            var started = m.Member.Name is { Length: > 0 };
            var healthy = false;
            var gateOk = !_lastProbed.TryGetValue(m.K, out var probed) || now - probed >= options.HealthIntervalSec;
            if (gateOk)
            {
                _lastProbed[m.K] = now;
                // Проба по имени узла сети контура (arch/etcdnode/04-placement.md).
                var status = await gateway.StatusAsync(
                    $"http://{PlainEtcdNodeDriver.NodeName(m.K)}:{PlainEtcdNodeDriver.ClientPortConst}", ct);
                healthy = status.IsSuccess;
            }
            else
            {
                // Гейт пробы закрыт (проба была недавно): данных нет — нет
                // факта, наблюдение узла пропускается (ProblemSince не
                // фиксируется: «молчит дольше NodeDeadSec» честнее без
                // фантомных проблем, arch/etcdnode/06-node-supervision.md).
                continue;
            }

            if (started && healthy)
            {
                _problemSince.Remove(m.K);
                if (nodeByK.TryGetValue(m.K, out var node) && node.State == ManagedNodeStates.Unreachable)
                    await PutStateAsync(m.K, ManagedNodeStates.Running, ct);
                continue;
            }

            // Проблема (unstarted ИЛИ молчание): фиксируем ПЕРВОЕ наблюдение.
            if (!_problemSince.TryGetValue(m.K, out var since))
            {
                since = now;
                _problemSince[m.K] = since;
            }

            // Положительный docker-факт: контейнер остановлен/отсутствует?
            // Слепая инспекция (Failed) — факта нет, замена не запускается.
            var inspect = await driver.InspectNodeAsync(m.K, ct);
            if (!inspect.IsSuccess)
                return Result<IReadOnlyList<ManagedDeadFact>>.Failed(inspect.Error!);
            var containerNotRunning = inspect.Value is not { Running: true };

            if (now - since > options.NodeDeadSec
                && nodeByK.TryGetValue(m.K, out var node2)
                && node2.State is ManagedNodeStates.Running or ManagedNodeStates.Unreachable)
                await PutStateAsync(m.K, ManagedNodeStates.Unreachable, ct);

            facts.Add(new ManagedDeadFact(
                m, since, EnvironmentMissing: containerNotRunning,
                ContainerNotRunning: containerNotRunning, DockerInspectionSucceeded: true));
            progress?.Mark();
        }

        return Result<IReadOnlyList<ManagedDeadFact>>.Success(facts);
    }

    /// <summary>Orphan-cleanup: объекты etcd-node-* (label воркера), чей номер
    /// не имеет члена в составе — контейнер/сервис + только атрибутированные
    /// тома сносятся драйвером (RemoveNodeAsync). Состав перечитывается
    /// НА МОМЕНТ решения: снимок начала тика устаревает, если доводка этого же
    /// тика добавила члена (свежеподнятый узел сносился как сирота —
    /// bootstrap-дедлок кворума); нечитаемый состав — мусорщик молчит
    /// (снос без факта небезопасен).</summary>
    public async Task<Result> OrphanCleanupAsync(CancellationToken ct)
    {
        var objects = await driver.ListNodeObjectsAsync(ct);
        if (!objects.IsSuccess)
            return Result.Failed(objects.Error!);
        var nodeObjects = objects.Value
            .Where(o => o.StartsWith("etcd-node-", StringComparison.Ordinal))
            .ToList();
        if (nodeObjects.Count == 0)
            return Result.Success();

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var (fresh, _) = EtcdContourMembers.Build(members.Value);
        var managedKs = fresh.Select(m => m.K).ToHashSet();
        foreach (var name in nodeObjects)
        {
            // etcd-node-<k> | etcd-node-<k>-data | etcd-node-<k>-snapshots
            var suffix = name["etcd-node-".Length..];
            var kPart = suffix.EndsWith("-data", StringComparison.Ordinal)
                ? suffix[..^5]
                : suffix.EndsWith("-snapshots", StringComparison.Ordinal) ? suffix[..^10] : suffix;
            if (!int.TryParse(kPart, out var k) || k <= 0 || managedKs.Contains(k))
                continue;
            await journal.WriteAsync("membership", "orphan-cleanup", claims.InstanceId, null, ct);
            var removed = await driver.RemoveNodeAsync(k, removeVolume: true, ct);
            if (!removed.IsSuccess)
                return Result.Failed(removed.Error!);
        }

        return Result.Success();
    }

    // Member list failover-перебором endpoints (состав на момент решения).
    private async Task<Result<IReadOnlyList<DataCluster.Shared.Etcd.Client.EtcdMember>>> MemberListFailoverAsync(
        CancellationToken ct)
    {
        Result<IReadOnlyList<DataCluster.Shared.Etcd.Client.EtcdMember>> last = default;
        foreach (var endpoint in endpoints)
        {
            var list = await gateway.MemberListAsync(endpoint, ct);
            if (list.IsSuccess)
                return list;
            last = list;
        }

        return Result<IReadOnlyList<DataCluster.Shared.Etcd.Client.EtcdMember>>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task PutStateAsync(int k, string state, CancellationToken ct)
    {
        foreach (var endpoint in endpoints)
        {
            var put = await gateway.PutAsync(endpoint, EtcdDomainKeys.StateKey(k), $"\"{state}\"", lease: null, ct);
            if (put.IsSuccess)
                return;
        }
    }
}
