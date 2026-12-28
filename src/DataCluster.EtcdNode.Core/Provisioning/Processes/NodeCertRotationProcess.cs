using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Автоматическая ротация сертов managed-узлов etcdnode
/// (spec.md §4.1–§4.4, arch/etcdnode/08-operability.md §1,
/// processes/l-etcdnode-server-cert.md): детерминированный отбор кандидатов по
/// CreatedRevision, проверка всех 5 условий полного восстановления перед
/// переходом к следующему узлу и запуск ровно одной замены за тик при свободном
/// бюджете типа <c>etcdnode</c>. Новых статус-ключей, клеймов и бюджетов нет;
/// формат /etcd/work не расширяется.</summary>
public sealed class NodeCertRotationProcess(
    IEtcdGateway gateway,
    string[] endpoints,
    EtcdProvisioningOptions options,
    IEtcdNodeDriver driver,
    EtcdNodeNeighborClient neighbor,
    MembershipProcess membership,
    EtcdWorkJournal journal,
    WorkerReconcileBudget budget,
    ILogger<NodeCertRotationProcess> logger)
{
    private const string Op = "cert-rotation";
    private const string Type = "etcdnode";

    /// <summary>Кандидаты на ротацию: только RUNNING managed-узлы (OQ-2:
    /// PROVISIONING/REMOVING ведутся A2/A5/A6), у которых отпечаток discovery
    /// отсутствует или не совпадает с отпечатком целевого серта узла
    /// (отсутствие любого из них = расхождение). Порядок — по CreatedRevision
    /// (ModRevision записи /etcd/nodes/used/&lt;name&gt;), затем Name (Ordinal).
    /// <paramref name="expectedThumbprintFor"/> — имя узла с намеренно
    /// отличающимся ожидаемым отпечатком для нега unit-теста; в проде не передаётся.</summary>
    public static IReadOnlyList<EtcdNodesParser.UsedName> SelectCandidates(
        IReadOnlyList<EtcdNodesParser.UsedName> used,
        IReadOnlyDictionary<string, string?> nodeStates,
        IReadOnlyDictionary<string, string?> discoveryThumbprints,
        IReadOnlyDictionary<string, string?> certThumbprints,
        string? expectedThumbprintFor = null)
    {
        var candidates = new List<EtcdNodesParser.UsedName>();
        foreach (var entry in used)
        {
            if (!nodeStates.TryGetValue(entry.Name, out var state)
                || !string.Equals(state, ManagedNodeStates.Running, StringComparison.Ordinal))
                continue;

            var discovered = discoveryThumbprints.GetValueOrDefault(entry.Name);
            var expected = certThumbprints.GetValueOrDefault(entry.Name);
            var mismatch = string.IsNullOrEmpty(discovered)
                || string.IsNullOrEmpty(expected)
                || !string.Equals(discovered, expected, StringComparison.Ordinal);
            if (mismatch || string.Equals(expectedThumbprintFor, entry.Name, StringComparison.Ordinal))
                candidates.Add(entry);
        }

        return candidates
            .OrderBy(c => c.ModRevision)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Признак полного восстановления — все 5 условий §4.2 без привязки
    /// к конкретному &lt;old name&gt; (OQ-3 вариант (а)): promoted + RUNNING,
    /// health-проба /healthz, совпадение отпечатка discovery и ключа серта
    /// нового узла активной замены (самого молодого managed-члена по
    /// CreatedRevision), кворум/состав, отсутствие любых осиротевших ключей ноды/
    /// сертов/docker-объектов своего installation ID. До удаления старых ключей
    /// условие (5) проверяется по tombstone state=REMOVING +
    /// /etcd/nodes/used/&lt;name&gt; и требует появления нового члена.</summary>
    public async Task<Result<bool>> IsRecoveredAsync(CancellationToken ct)
    {
        try
        {
            var status = await StatusFailoverAsync(ct);
            if (!status.IsSuccess)
                return Result<bool>.Failed(status.Error!);
            var leaderId = status.Value.LeaderMemberId;

            var members = await MemberListFailoverAsync(ct);
            if (!members.IsSuccess)
                return Result<bool>.Failed(members.Error!);

            var configKv = await GetFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
            if (!configKv.IsSuccess)
                return Result<bool>.Failed(configKv.Error!);
            var config = configKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;

            var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
            if (!nodesRange.IsSuccess)
                return Result<bool>.Failed(nodesRange.Error!);
            var nodes = EtcdNodesParser.Parse(nodesRange.Value);
            var used = EtcdNodesParser.ParseUsed(nodesRange.Value);

            var certRange = await RangeFailoverAsync(EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            if (!certRange.IsSuccess)
                return Result<bool>.Failed(certRange.Error!);
            var certByKey = certRange.Value.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);

            var apiRange = await RangeFailoverAsync(EtcdDomainKeys.ApiPrefix, ct);
            if (!apiRange.IsSuccess)
                return Result<bool>.Failed(apiRange.Error!);
            var apiByKey = apiRange.Value.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);

            var commonKv = await GetFailoverAsync(EtcdDomainKeys.CertKey, ct);
            if (!commonKv.IsSuccess)
                return Result<bool>.Failed(commonKv.Error!);
            // Открытая грань /healthz доверяет публичному CA контура; без ключа — системное доверие.
            var clientCaPem = commonKv.Value is { } common
                ? ApiTlsJson.ParseServer(common.Value)?.ClientCaPem
                : null;

            if (options.InstallationId is not { } installationId)
                return Result<bool>.Failed(new ApplicationException(
                    "installation ID is missing or invalid — recovery check is fail-closed"));

            var dockerObjects = await driver.ListNodeObjectsAsync(installationId, ct);
            if (!dockerObjects.IsSuccess)
                return Result<bool>.Failed(dockerObjects.Error!);
            var runningNodeIds = await driver.ListRunningNodeIdsAsync(installationId, ct);
            if (!runningNodeIds.IsSuccess)
                return Result<bool>.Failed(runningNodeIds.Error!);

            var (managed, external) = EtcdContourMembers.Build(members.Value, used, installationId);
            var statesByNodeId = nodes.ToDictionary(n => n.NodeId, n => n.State, StringComparer.Ordinal);
            var memberNodeIds = managed.Select(m => m.NodeId).ToHashSet(StringComparer.Ordinal);
            var managedNames = managed.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
            var runningIds = runningNodeIds.Value.ToHashSet(StringComparer.Ordinal);

            // Tombstone активной замены и реестр имён до удаления старых ключей
            // (OQ-3 вариант (а)); вычисляются до условий (1)/(4), чтобы не зафиксировать
            // ложный done до появления нового члена (после ReplaceNamedAsync, до AddAsync).
            var tombstonedNodeIds = nodes
                .Where(n => string.Equals(n.State, ManagedNodeStates.Removing, StringComparison.Ordinal)
                    && !memberNodeIds.Contains(n.NodeId))
                .Select(n => n.NodeId)
                .ToHashSet(StringComparer.Ordinal);
            var tombstonedUsedNames = used
                .Where(u => tombstonedNodeIds.Contains(u.NodeId))
                .Select(u => u.Name)
                .ToHashSet(StringComparer.Ordinal);
            var usedNames = used.Select(u => u.Name).ToHashSet(StringComparer.Ordinal);

            // Новый узел активной замены — самый молодой managed-член по
            // CreatedRevision (без привязки к <old name>); при наличии tombstone
            // его CreatedRevision обязан быть выше удаляемой записи used.
            var newestManaged = managed
                .OrderByDescending(m => m.CreatedRevision)
                .ThenByDescending(m => m.Name, StringComparer.Ordinal)
                .FirstOrDefault();
            var tombstonedMaxRevision = used
                .Where(u => tombstonedUsedNames.Contains(u.Name))
                .Select(u => u.ModRevision)
                .DefaultIfEmpty(0UL)
                .Max();

            // (1) новый member promoted (не learner) и его state == RUNNING;
            // до появления нового члена активной замены восстановления нет.
            if (managed.Count == 0 || managed.Any(m => m.Member.IsLearner
                    || !string.Equals(statesByNodeId.GetValueOrDefault(m.NodeId),
                        ManagedNodeStates.Running, StringComparison.Ordinal))
                || (tombstonedNodeIds.Count > 0
                    && (newestManaged is null || newestManaged.CreatedRevision <= tombstonedMaxRevision)))
                return Result<bool>.Success(false);

            // (2) health-проба открытой грани :8080/healthz (GetHealthAsync добавляет суффикс).
            foreach (var m in managed)
            {
                var health = await neighbor.GetHealthAsync($"https://{m.Name}:8080", clientCaPem, ct);
                if (!health.IsSuccess)
                {
                    logger.LogWarning("cert-rotation: health probe failed for {Node}: {Reason}",
                        m.Name, health.Error!.Message);
                    return Result<bool>.Success(false);
                }
            }

            // (3) discovery /etcd/api/<new name> == отпечаток ключа серта НОВОГО
            // узла активной замены; остальные узлы очереди в переходный период
            // ещё могут быть не ротированы (spec.md §4.1).
            if (newestManaged is null
                || !ApiDiscoveryThumbprintMatches(apiByKey, certByKey, newestManaged.Name))
                return Result<bool>.Success(false);

            // (4) кворум (external + N ≥ 3), лидер etcd известен, состав = декларации.
            if (config is null || leaderId is null
                || members.Value.All(m => m.Id != leaderId.Value)
                || managed.Count != config.Nodes
                || external.Count + config.Nodes < 3)
                return Result<bool>.Success(false);

            // (5) отсутствие любых осиротевших ключей ноды/сертов/docker-объектов.
            // До удаления старых ключей их наличие допустимо только при tombstone
            // REMOVING + /etcd/nodes/used/<name> с CreatedRevision ниже нового члена.
            // /etcd/nodes/<n>/{state,placed_on} без члена: только tombstone REMOVING.
            if (nodes.Any(n => !memberNodeIds.Contains(n.NodeId)
                    && !tombstonedNodeIds.Contains(n.NodeId)))
                return Result<bool>.Success(false);
            // /etcd/nodes/used/<name> без члена: только запись, парная tombstone REMOVING.
            foreach (var entry in used.Where(u => !memberNodeIds.Contains(u.NodeId)))
                if (!tombstonedUsedNames.Contains(entry.Name))
                    return Result<bool>.Success(false);
            // Серты без записи used — сироты; серт удаляемого узла чистится в A6 вместе с ключами.
            foreach (var key in certByKey.Keys)
            {
                var name = key[EtcdDomainKeys.EtcdNodeServerCertsPrefix.Length..];
                if (!usedNames.Contains(name))
                    return Result<bool>.Success(false);
            }
            // Docker-объекты своего installation ID: только текущие managed-узлы.
            foreach (var o in dockerObjects.Value)
            {
                if (!EtcdNodeName.TryParseDockerObjectName(o, installationId, out var parts))
                    continue;
                if (!managedNames.Contains(parts.Name))
                    return Result<bool>.Success(false);
            }
            // Активные/запущенные docker-объекты вне member list блокируют восстановление.
            if (runningIds.Any(id => !memberNodeIds.Contains(id)))
                return Result<bool>.Success(false);

            return Result<bool>.Success(true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Result<bool>.Failed(e);
        }
    }

    /// <summary>Один тик ротации: приоритет (1) — начатая замена непрерываема и
    /// ожидает полного восстановления (при успехе journal cert-rotation/done),
    /// бюджет <c>etcdnode</c> не списывается; приоритет (3) — не более одного
    /// нового кандидата на тик (journal cert-rotation/start + ReplaceNamedAsync)
    /// и только при свободном бюджете <c>etcdnode</c>. Отсутствие кандидата —
    /// Success без мутаций; отказы — Result.Failed.</summary>
    public async Task<Result> TickAsync(CancellationToken ct)
    {
        try
        {
            var status = await StatusFailoverAsync(ct);
            if (!status.IsSuccess)
            {
                logger.LogWarning("cert-rotation: etcd status failed: {Reason}", status.Error!.Message);
                return Result.Failed(status.Error!);
            }
            if (status.Value.LeaderMemberId is null)
            {
                logger.LogWarning("cert-rotation: etcd leader is not known");
                return Result.Failed(new ApplicationException("etcd leader is not known"));
            }

            var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
            if (!nodesRange.IsSuccess)
            {
                logger.LogWarning("cert-rotation: range /etcd/nodes/ failed: {Reason}", nodesRange.Error!.Message);
                return Result.Failed(nodesRange.Error!);
            }
            var nodes = EtcdNodesParser.Parse(nodesRange.Value);
            var used = EtcdNodesParser.ParseUsed(nodesRange.Value);

            var certRange = await RangeFailoverAsync(EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
            if (!certRange.IsSuccess)
            {
                logger.LogWarning("cert-rotation: range /workers/api_tls/servers/etcdnode/ failed: {Reason}",
                    certRange.Error!.Message);
                return Result.Failed(certRange.Error!);
            }
            var apiRange = await RangeFailoverAsync(EtcdDomainKeys.ApiPrefix, ct);
            if (!apiRange.IsSuccess)
            {
                logger.LogWarning("cert-rotation: range /etcd/api/ failed: {Reason}", apiRange.Error!.Message);
                return Result.Failed(apiRange.Error!);
            }

            var active = await membership.HasActiveReplacementAsync(ct);
            if (!active.IsSuccess)
            {
                logger.LogWarning("cert-rotation: active replacement probe failed: {Reason}", active.Error!.Message);
                return Result.Failed(active.Error!);
            }

            var instance = await LeaderInstanceAsync(ct);
            logger.LogInformation(
                "cert-rotation: tick leader={Instance} used={Used} nodes={Nodes} api={Api} certs={Certs} active={Active}",
                instance, used.Count, nodes.Count, apiRange.Value.Count, certRange.Value.Count, active.Value);

            if (active.Value)
            {
                // Приоритет (1): начатую замену доводим до конца — непрерываема
                // операциями состава и бюджетом типа etcdnode (08-operability.md §1);
                // новый кандидат на этом тике не стартует.
                var recovered = await IsRecoveredAsync(ct);
                if (!recovered.IsSuccess)
                {
                    logger.LogWarning("cert-rotation: recovery probe failed: {Reason}", recovered.Error!.Message);
                    return Result.Failed(recovered.Error!);
                }
                if (!recovered.Value)
                {
                    logger.LogInformation("cert-rotation: active replacement is not fully recovered yet");
                    return Result.Success();
                }
                return await journal.WriteAsync(Op, "done", instance, null, ct);
            }

            var statesByNodeId = nodes.ToDictionary(n => n.NodeId, n => n.State, StringComparer.Ordinal);
            var nodeStates = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var entry in used)
                nodeStates[entry.Name] = statesByNodeId.GetValueOrDefault(entry.NodeId);

            var discoveryThumbprints = ParseDiscoveryThumbprints(apiRange.Value);
            var certThumbprints = ParseCertThumbprints(certRange.Value);

            // Приоритет (2) над (3) на всей длительности операции состава
            // (arch/etcdnode/08-operability.md §1): новая ротация не стартует,
            // пока декларация не сошлась, есть PROVISIONING/REMOVING или
            // незавершённая запись /etcd/work.
            var composition = await HasPendingCompositionAsync(ct);
            if (!composition.IsSuccess)
            {
                logger.LogWarning("cert-rotation: composition probe failed: {Reason}", composition.Error!.Message);
                return Result.Failed(composition.Error!);
            }
            if (composition.Value)
            {
                logger.LogInformation("cert-rotation: deferred candidates — composition is in progress");
                return Result.Success();
            }

            var candidate = SelectCandidates(used, nodeStates, discoveryThumbprints, certThumbprints)
                .FirstOrDefault();
            if (candidate is null)
            {
                logger.LogInformation("cert-rotation: no candidates among {Used} RUNNING managed nodes",
                    used.Count);
                return Result.Success();
            }

            // Кандидат-лидер: до начала замены передаём лидерство здоровому голосующему
            // managed-узлу с минимальным CreatedRevision (l-etcdnode-server-cert.md §2,
            // d-seed-lifecycle.md §2 TRANSFERRING_LEADER). A2/A3/A4 и guard
            // ReplaceNamedAsync не ослабляются: замену бывшего лидера ведёт новый
            // держатель /etcd/leader на следующем тике по факту ключей.
            var members = await MemberListFailoverAsync(ct);
            if (!members.IsSuccess)
            {
                logger.LogWarning("cert-rotation: member list failed: {Reason}", members.Error!.Message);
                return Result.Failed(members.Error!);
            }
            var candidateMember = members.Value.FirstOrDefault(
                m => string.Equals(m.Name, candidate.Name, StringComparison.Ordinal));
            if (candidateMember is not null && candidateMember.Id == status.Value.LeaderMemberId.Value)
            {
                logger.LogInformation("cert-rotation: candidate {Node} is etcd leader — transfer deferred",
                    candidate.Name);
                var target = await PickHealthyLeaderTargetAsync(
                    members.Value, used, nodeStates, status.Value.LeaderMemberId.Value, ct);
                if (target is not null)
                {
                    var moved = await gateway.MoveLeaderAsync(
                        EtcdDomainKeys.LocalEndpoint, target.Member.Id, ct);
                    if (moved.IsSuccess)
                    {
                        logger.LogInformation(
                            "cert-rotation: transferred etcd leader from {Node} to {Target}",
                            candidate.Name, target.Name);
                        return Result.Success();
                    }

                    // Причина без секретов; transient-отказ — повтор на следующем тике.
                    logger.LogWarning(
                        "cert-rotation: move-leader from {Node} to {Target} failed (reason: move-leader-failed)",
                        candidate.Name, target.Name);
                }

                // Нет здорового адресата или неудача move-leader: без мутаций, повтор тиком.
                logger.LogWarning("cert-rotation: no healthy move-leader target for {Node}", candidate.Name);
                return Result.Success();
            }

            // Приоритет (3): новый кандидат стартует только при свободном бюджете
            // структурных операций типа etcdnode (приоритет (2) важнее).
            if (!budget.TryConsume(Type))
            {
                logger.LogInformation(
                    "cert-rotation: deferred candidate {Node} — etcdnode reconcile budget already consumed",
                    candidate.Name);
                return Result.Success();
            }

            var reason = ReasonWithoutSecrets(nodeStates, discoveryThumbprints, certThumbprints, candidate.Name);
            var started = await journal.WriteAsync(Op, "start", instance, reason, ct);
            if (!started.IsSuccess)
            {
                logger.LogWarning("cert-rotation: journal start failed for {Node}: {Reason}",
                    candidate.Name, started.Error!.Message);
                return Result.Failed(started.Error!);
            }
            logger.LogWarning("cert-rotation: starting replacement for {Node} ({Reason})",
                candidate.Name, reason);
            var replaced = await membership.ReplaceNamedAsync(candidate.Name, ct);
            if (!replaced.IsSuccess)
                logger.LogWarning("cert-rotation: replace failed for {Node}: {Reason}",
                    candidate.Name, replaced.Error!.Message);
            return replaced;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Result.Failed(e);
        }
    }

    /// <summary>Цель move-leader: детерминированный минимальный CreatedRevision среди
    /// здоровых голосующих managed-узлов (<c>state=RUNNING</c>, не learner, отвечает
    /// <c>/v3/maintenance/status</c>), отличных от текущего лидера; без отдельного
    /// предпочтения узлам с совпадающим отпечатком (l-etcdnode-server-cert.md §2).</summary>
    private async Task<ManagedMember?> PickHealthyLeaderTargetAsync(
        IReadOnlyList<EtcdMember> members,
        IReadOnlyList<EtcdNodesParser.UsedName> used,
        IReadOnlyDictionary<string, string?> nodeStates,
        ulong leaderId,
        CancellationToken ct)
    {
        var (managed, _) = EtcdContourMembers.Build(members, used, options.InstallationId);
        foreach (var m in managed
                     .Where(x => x.Member.Id != leaderId)
                     .OrderBy(x => x.CreatedRevision)
                     .ThenBy(x => x.Name, StringComparer.Ordinal))
        {
            if (m.Member.IsLearner) continue;
            if (!string.Equals(nodeStates.GetValueOrDefault(m.Name),
                    ManagedNodeStates.Running, StringComparison.Ordinal)) continue;
            var probe = await gateway.StatusAsync($"http://{m.Name}:2379", ct);
            if (probe.IsSuccess) return m;
        }

        return null;
    }

    /// <summary>Признак незавершённой операции состава (приоритет (2)):
    /// config.Nodes != managed.Count, PROVISIONING/REMOVING в /etcd/nodes/ или
    /// /etcd/work с op=membership и незавершённой фазой (не done и не
    /// cleanup-orphans: последняя пишется A6 без последующего done, когда
    /// состав уже сошёлся).</summary>
    private async Task<Result<bool>> HasPendingCompositionAsync(CancellationToken ct)
    {
        var configKv = await GetFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
        if (!configKv.IsSuccess)
            return Result<bool>.Failed(configKv.Error!);
        var config = configKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result<bool>.Failed(members.Error!);

        var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!nodesRange.IsSuccess)
            return Result<bool>.Failed(nodesRange.Error!);
        var parsedNodes = EtcdNodesParser.Parse(nodesRange.Value);
        var used = EtcdNodesParser.ParseUsed(nodesRange.Value);

        var work = await GetFailoverAsync(EtcdWorkJournal.Key, ct);
        if (!work.IsSuccess)
            return Result<bool>.Failed(work.Error!);

        var (managed, _) = EtcdContourMembers.Build(members.Value, used, options.InstallationId);
        if (config is null || config.Nodes != managed.Count)
            return Result<bool>.Success(true);
        if (parsedNodes.Any(n => n.State is ManagedNodeStates.Provisioning or ManagedNodeStates.Removing))
            return Result<bool>.Success(true);
        return Result<bool>.Success(HasUnfinishedMembershipWork(work.Value?.Value));
    }

    private static bool HasUnfinishedMembershipWork(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("op", out var op)
                   && op.ValueKind == JsonValueKind.String
                   && string.Equals(op.GetString(), "membership", StringComparison.Ordinal)
                   && doc.RootElement.TryGetProperty("phase", out var phase)
                   && phase.ValueKind == JsonValueKind.String
                   && phase.GetString() is { } value
                   && !string.Equals(value, "done", StringComparison.Ordinal)
                   && !string.Equals(value, "cleanup-orphans", StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ApiDiscoveryThumbprintMatches(
        IReadOnlyDictionary<string, string> apiByKey,
        IReadOnlyDictionary<string, string> certByKey,
        string name)
    {
        if (!apiByKey.TryGetValue(EtcdDomainKeys.ApiPrefix + name, out var apiJson)
            || !certByKey.TryGetValue(EtcdDomainKeys.NodeServerCertKey(name), out var certJson))
            return false;
        var material = ApiTlsJson.ParseWorkerServer(certJson);
        if (material is null)
            return false;
        string? discovered;
        try
        {
            using var doc = JsonDocument.Parse(apiJson);
            discovered = doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("cert_thumbprint", out var thumb)
                && thumb.ValueKind == JsonValueKind.String
                ? thumb.GetString()
                : null;
        }
        catch (JsonException)
        {
            return false;
        }

        if (string.IsNullOrEmpty(discovered))
            return false;
        try
        {
            return string.Equals(discovered, ApiTlsValidator.Thumbprint(material.CertPem), StringComparison.Ordinal);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static Dictionary<string, string?> ParseDiscoveryThumbprints(IReadOnlyList<Kv> kvs)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var kv in kvs)
        {
            var name = kv.Key[EtcdDomainKeys.ApiPrefix.Length..];
            string? thumb = null;
            try
            {
                using var doc = JsonDocument.Parse(kv.Value);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("cert_thumbprint", out var prop)
                    && prop.ValueKind == JsonValueKind.String)
                    thumb = prop.GetString();
            }
            catch (JsonException)
            {
                // Отсутствие/битый JSON discovery = расхождение.
            }
            result[name] = thumb;
        }
        return result;
    }

    private static Dictionary<string, string?> ParseCertThumbprints(IReadOnlyList<Kv> kvs)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var kv in kvs)
        {
            var name = kv.Key[EtcdDomainKeys.EtcdNodeServerCertsPrefix.Length..];
            var material = ApiTlsJson.ParseWorkerServer(kv.Value);
            string? thumb = null;
            if (material is not null)
            {
                try
                {
                    thumb = ApiTlsValidator.Thumbprint(material.CertPem);
                }
                catch (CryptographicException)
                {
                    // Битый PEM = расхождение.
                }
            }
            result[name] = thumb;
        }
        return result;
    }

    private static string ReasonWithoutSecrets(
        IReadOnlyDictionary<string, string?> nodeStates,
        IReadOnlyDictionary<string, string?> discoveryThumbprints,
        IReadOnlyDictionary<string, string?> certThumbprints,
        string name)
    {
        if (!discoveryThumbprints.TryGetValue(name, out var discovered) || string.IsNullOrEmpty(discovered))
            return "discovery-thumbprint-missing";
        if (!certThumbprints.TryGetValue(name, out var expected) || string.IsNullOrEmpty(expected))
            return "cert-thumbprint-missing";
        if (!string.Equals(nodeStates.GetValueOrDefault(name), ManagedNodeStates.Running, StringComparison.Ordinal))
            return "node-not-running";
        return "cert-thumbprint-mismatch";
    }

    private async Task<string> LeaderInstanceAsync(CancellationToken ct)
    {
        var claim = await GetFailoverAsync(EtcdDomainKeys.LeaderKey, ct);
        if (claim.IsSuccess && claim.Value is { } kv)
        {
            try
            {
                using var doc = JsonDocument.Parse(kv.Value);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("instance", out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && prop.GetString() is { Length: > 0 } instance)
                    return instance;
            }
            catch (JsonException)
            {
                // Фоллбэк на нейтральную метку без секретов.
            }
        }
        return options.InstallationId is { } id
            ? id.ToString("x4", CultureInfo.InvariantCulture)
            : "etcdnode-leader";
    }

    private async Task<Result<EtcdStatusPayload>> StatusFailoverAsync(CancellationToken ct)
    {
        Result<EtcdStatusPayload> last = default;
        foreach (var endpoint in endpoints)
        {
            var status = await gateway.StatusAsync(endpoint, ct);
            if (status.IsSuccess)
                return status;
            last = status;
        }
        return Result<EtcdStatusPayload>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result<IReadOnlyList<EtcdMember>>> MemberListFailoverAsync(CancellationToken ct)
    {
        Result<IReadOnlyList<EtcdMember>> last = default;
        foreach (var endpoint in endpoints)
        {
            var list = await gateway.MemberListAsync(endpoint, ct);
            if (list.IsSuccess)
                return list;
            last = list;
        }
        return Result<IReadOnlyList<EtcdMember>>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result<Kv?>> GetFailoverAsync(string key, CancellationToken ct)
    {
        Result<Kv?> last = default;
        foreach (var endpoint in endpoints)
        {
            var got = await gateway.GetAsync(endpoint, key, ct);
            if (got.IsSuccess)
                return got;
            last = got;
        }
        return Result<Kv?>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result<IReadOnlyList<Kv>>> RangeFailoverAsync(string prefix, CancellationToken ct)
    {
        Result<IReadOnlyList<Kv>> last = default;
        foreach (var endpoint in endpoints)
        {
            var range = await gateway.RangeAsync(endpoint, prefix, ct);
            if (range.IsSuccess)
                return range;
            last = range;
        }
        return Result<IReadOnlyList<Kv>>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }
}
