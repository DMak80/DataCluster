using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Доводка состава managed-узлов etcd (arch/etcdnode/05-membership.md): недобор
/// декларации /etcd/config → add-learner → provision → promote; перебор →
/// вывод старейшего не-лидера (кворум-гвард ≥3 после вывода); полная замена
/// члена: member remove → tombstone REMOVING → новый learner с новым
/// member-ID и новым случайным именем → новый контейнер и новые тома → promote. Каждый
/// шаг перепроверяет факт (идемпотентность); one-shot за тик: одна
/// структурная операция — следующий тик продолжает. Журнал фаз —
/// EtcdWorkJournal (add-learner/promoting/removing/replacing).</summary>
public sealed class MembershipProcess(
    DataCluster.Shared.Etcd.Client.IEtcdGateway gateway,
    string[] endpoints,
    EtcdWorkJournal journal,
    IEtcdNodeDriver driver,
    EtcdNodeProvisioner provisioner,
    ClaimStore claims,
    EtcdProvisioningOptions options,
    IEtcdNodePasswordDelivery passwordDelivery,
    ILoopProgress? progress = null,
    ApiTlsProcess? apiTls = null)
{
    private const string Op = "membership";

    /// <summary>Последняя успешная структурная операция тика ("add"/"remove"/"promote"/"replace")
    /// для общего бюджета имплементера etcdnode (план stage-3 Task 5, Task 6).</summary>
    public string? LastStructuralOp { get; private set; }

    /// <summary>Тик доводки (только лидер ReconcileLoop): deadFacts —
    /// наблюдения supervisor. Возвращает transient-Failed —
    /// следующий тик продолжает.</summary>
    public async Task<Result> TickAsync(
        IReadOnlyList<ManagedDeadFact> deadFacts, CancellationToken ct)
    {
        LastStructuralOp = null;
        // Кворум-гейт цикла: без лидера состав не трогаем (наблюдение кластером).
        var status = await StatusFailoverAsync(ct);
        if (!status.IsSuccess)
            return Result.Failed(status.Error!);
        var leaderId = status.Value.LeaderMemberId;

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);

        // Декларация: нет/битая — только наблюдение (надзор без структурных).
        var configKv = await GetFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
        if (!configKv.IsSuccess)
            return Result.Failed(configKv.Error!);
        var config = configKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;
        if (config is null)
            return Result.Success();

        var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!nodesRange.IsSuccess)
            return Result.Failed(nodesRange.Error!);
        var nodes = EtcdNodesParser.Parse(nodesRange.Value);
        var used = EtcdNodesParser.ParseUsed(nodesRange.Value);
        var (managed, external) = EtcdContourMembers.Build(members.Value, used, options.InstallationId);

        // In-progress resume: PROVISIONING-узел с членом — доводим контейнер
        // (краш-окно могло оставить узел без него), затем promote (member
        // добавлен — promote ретраится тиками до синхронизации).
        var inProgress = managed.FirstOrDefault(m =>
            nodes.FirstOrDefault(n => n.NodeId == m.NodeId) is { State: not null } node
            && node.State == ManagedNodeStates.Provisioning);

        // Приоритет (1): начатая замена непрерываема — tombstone REMOVING или
        // PROVISIONING по факту ключей. Выполняем ТОЛЬКО ветку продолжения,
        // не вызывая A3/A4 поверх незавершённой замены
        // (arch/etcdnode/08-operability.md §1, processes/a-membership.md A2/A5/A6).
        if (MembershipDecisions.HasInProgressReplacement(nodes, used))
        {
            if (inProgress is { } resuming)
                return await ResumeAsync(resuming, ct);
            if (managed.Count < config.Nodes)
                return await AddAsync(members.Value, used, nodes, ct);
            return await CleanupOrphanKeysAsync(nodes, ct);
        }

        // Полная замена: DetectDeadReplacement требует известного лидера,
        // не-лидера и успешной инспекции docker; положительно остановленный/отсутствующий
        // — немедленно, running + health-молчание — после NodeDeadSec. Старый
        // member выводится, контейнер и атрибутированные тома удаляются, state
        // сохраняется как tombstone REMOVING; новый узел добавится следующим тиком.
        // Гейт здорового кворума цикла — лидер жив; ≥3-гвард перебора к
        // замене НЕ применяется: замена сохраняет итоговый состав, окно с
        // меньшим числом voting в 3-членном контуре — принятый риск R1
        // (мёртвый член не голосует, arch/etcdnode/05-membership.md).
        var dead = MembershipDecisions.DetectDeadReplacement(
            deadFacts, options.NodeDeadSec, leaderId,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (dead is { } replacing)
            return await RemoveAsync(replacing.Name, replacing.NodeId, replacing.Member.Id, "replacing",
                removeVolume: true, keepTombstone: true, ct);

        // Перебор: вывод самого старого не-лидера (CreatedRevision) под кворум-гвардом (итог =
        // managed + внешние − выводимый ≥ 3, arch/etcdnode/07-api.md §1).
        if (managed.Count > config.Nodes)
        {
            var candidate = MembershipDecisions.PickRemoveCandidate(managed, leaderId);
            if (candidate is { } over
                && MembershipDecisions.QuorumRemoveGuard(managed.Count + external.Count - 1))
                return await RemoveAsync(over.Name, over.NodeId, over.Member.Id, "removing",
                    removeVolume: true, keepTombstone: false, ct, used);
        }

        // Недобор: доводим состав до декларации (add-learner → provision →
        // promote; promote-in-sync — уже этим же вызовом).
        if (managed.Count < config.Nodes)
            return await AddAsync(members.Value, used, nodes, ct);

        // Состав сошёлся — reconcile-чистка осиротевших ключей (takeover-доводка):
        // /etcd/nodes/<n>/{state,placed_on} и /etcd/nodes/used/<name> без члена в
        // составе и без активного docker-объекта — краш-окно вывода не оставляет
        // вечных ключей.
        return await CleanupOrphanKeysAsync(nodes, ct);
    }

    private async Task<Result> AddAsync(
        IReadOnlyList<DataCluster.Shared.Etcd.Client.EtcdMember> allMembers,
        IReadOnlyList<EtcdNodesParser.UsedName> used,
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes, CancellationToken ct)
    {
        // Fail-closed при отсутствии/невалидном installation ID — ДО записи
        // листов, /etcd/nodes/used/ и member add (00-etcd-contract.md §5).
        if (options.InstallationId is not { } installationId)
            return Result.Failed(new ApplicationException(
                "installation ID is missing or invalid — adding a member is fail-closed"));

        // Занятые имена: текущий реестр /etcd/nodes/used/, активные и tombstone-узлы
        // nodes[].NodeId, свежий member list и docker-объекты (A5).
        var occupiedNames = new HashSet<string>(used.Select(u => u.Name), StringComparer.Ordinal);
        var usedRevisions = used.ToDictionary(u => u.Name, u => u.ModRevision, StringComparer.Ordinal);
        foreach (var n in nodes)
        {
            if (ulong.TryParse(n.NodeId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var nodeNum))
                occupiedNames.Add(EtcdNodeName.Format(installationId, nodeNum));
        }
        foreach (var m in allMembers)
        {
            if (m.Name is { Length: > 0 }) occupiedNames.Add(m.Name);
            if (EtcdContourMembers.TryResolve(m, installationId, usedRevisions, out var resolved))
                occupiedNames.Add(resolved.Name);
        }
        var dockerObjects = await driver.ListNodeObjectsAsync(installationId, ct);
        if (!dockerObjects.IsSuccess)
            return Result.Failed(dockerObjects.Error!);
        foreach (var o in dockerObjects.Value)
            if (EtcdNodeName.TryParseDockerObjectName(o, installationId, out var parsed))
                occupiedNames.Add(parsed.Name);

        var nodeName = EtcdNodeName.Generate(installationId, occupiedNames);
        if (!EtcdNodeName.TryParse(nodeName, out var parts))
            return Result.Failed(new ApplicationException($"generated invalid managed node name {nodeName}"));
        var nodeId = parts.NodeId.ToString("x16", CultureInfo.InvariantCulture);

        // Placement: Plain — единственный хост таблицы; Swarm — анти-аффинити.
        string host;
        if (string.Equals(options.Mode, "Swarm", StringComparison.OrdinalIgnoreCase))
        {
            var swarmNodes = await driver.GetSwarmNodesAsync(ct);
            if (!swarmNodes.IsSuccess)
                return Result.Failed(swarmNodes.Error!);
            var placed = PlacementFailoverAsync(swarmNodes.Value, nodes);
            if (!placed.IsSuccess)
                return Result.Failed(placed.Error!);
            host = placed.Value;
        }
        else
        {
            host = options.PlainHost;
        }

        await journal.WriteAsync(Op, "add-learner", claims.InstanceId, null, ct);

        // Единая однократная NotExists-запись ДО member add:
        // /etcd/nodes/<n>/{state,placed_on} и /etcd/nodes/used/<name>=<n>.
        // ModRevision записи used = CreatedRevision узла (00 §1, A5).
        var stateKey = EtcdDomainKeys.StateKey(nodeId);
        var placedKey = EtcdDomainKeys.PlacedOnKey(nodeId);
        var usedKey = EtcdDomainKeys.UsedNameKey(nodeName);
        var initial = await TxnFailoverAsync(
            TxnRequest.Of(
                [TxnCompare.NotExists(usedKey), TxnCompare.NotExists(stateKey)],
                [
                    new TxnOp.Put(stateKey, $"\"{ManagedNodeStates.NotInitialized}\"", null),
                    new TxnOp.Put(placedKey, $"\"{host}\"", null),
                    new TxnOp.Put(usedKey, nodeId, null),
                ]), ct);
        if (!initial.IsSuccess)
            return Result.Failed(initial.Error!);
        if (!initial.Value.Succeeded)
            return Result.Failed(new ApplicationException(
                $"node name {nodeName} was already issued concurrently — retry next tick"));

        // Член: learner по peer-URL имени сети (детект-паттерн). Мутирующий
        // member-RPC — на клиентский URL лидера etcd (05-membership.md §6).
        var added = await MemberMutationAsync(
            (e, c) => gateway.MemberAddAsync(
                e, [$"http://{nodeName}:2380"], isLearner: true, nodeName, c), ct);
        if (!added.IsSuccess)
        {
            // Откат member-add: имя не переиспользуется — state →
            // tombstone REMOVING без member remove, ключи НЕ удалять.
            await PutFailoverAsync(stateKey, $"\"{ManagedNodeStates.Removing}\"", ct);
            return Result.Failed(added.Error!);
        }
        var addedMember = added.Value;

        var provisioningPut = await PutFailoverAsync(stateKey, $"\"{ManagedNodeStates.Provisioning}\"", ct);
        if (!provisioningPut.IsSuccess)
            return Result.Failed(provisioningPut.Error!);

        // Выпуск постоянного серта managed-узла ДО создания контейнера
        // (l-etcdnode-server-cert.md §3, a-membership.md A5); при ISSUE_FAILED
        // контейнер не создаётся, повтор на следующем тике. Постоянный серт узла
        // НЕ передаётся в env: агент читает его из локального etcd по ключу
        // /workers/api_tls/servers/etcdnode/<name> с fail-fast без фоллбэка.
        if (apiTls is not null)
        {
            var nodeCert = await apiTls.IssueNodeServerCertAsync(nodeName, ct);
            if (!nodeCert.IsSuccess)
                return Result.Failed(nodeCert.Error!);

            // Fail-closed чтение /workers/api_tls/etcdnode: без client_ca_pem
            // managed-узел не стартует. В существующие env
            // ETCDNODE_API_TLS_{CERT,KEY,CLIENT_CA} передаётся ТОЛЬКО временный
            // серт на <name> (5 минут, общий корневой CA, без записи в etcd)
            // исключительно для POST /api/etcd/password (01-agent.md §3–§4).
            var commonRead = await GetFailoverAsync(EtcdDomainKeys.CertKey, ct);
            if (!commonRead.IsSuccess)
                return Result.Failed(commonRead.Error!);
            var common = commonRead.Value is { } certKv
                ? ApiTlsJson.ParseServer(certKv.Value)
                : null;
            if (common is null || string.IsNullOrWhiteSpace(common.ClientCaPem))
                return Result.Failed(new ApplicationException(
                    "client_ca_pem is missing or invalid in /workers/api_tls/etcdnode — fail-closed"));
            var tempCert = await apiTls.IssueTempNodeServerCertAsync(nodeName, ct);
            if (!tempCert.IsSuccess)
                return Result.Failed(tempCert.Error!);
            options.ApiTlsMaterial = new ApiTlsMaterial(
                tempCert.Value.CertPem, tempCert.Value.KeyPem, common.ClientCaPem,
                options.ApiTlsMaterial?.ClientCertPem, options.ApiTlsMaterial?.ClientKeyPem);
        }

        // Контейнер (сеть контура, флаги EtcdNodeSpecBuilder, адресация —
        // имена сети); initial-cluster — полный состав для join (без него etcd
        // не может fetch cluster info при state=existing).
        var initialCluster = EtcdNodeSpecBuilder.InitialCluster(allMembers, nodeName);
        var (hasMaterial, cmd, env) = EtcdNodeSpecBuilder.Build(nodeName, options, initialCluster);
        if (!hasMaterial)
        {
            // Нет API TLS-материала (задача 7) — контейнер не стартует API;
            // transient: узел остаётся PROVISIONING, тик доводки (ResumeAsync)
            // повторит следующим (ApiTlsProcess перевыпустит ключ).
            return Result.Failed(new InvalidOperationException(
                $"API TLS material is not available for {nodeName} — retry next tick"));
        }
        var spec = new EtcdNodeSpec(
            nodeName, host, options.Image, cmd, env, options.Network);
        var ensured = await provisioner.EnsureNodeAsync(spec, ct);
        if (!ensured.IsSuccess)
        {
            // Терминальный отказ контейнера: откат члена + контейнера/атрибутированных
            // томов, tombstone REMOVING; retry следующим тиком новым именем.
            await RemoveAsync(nodeName, nodeId, addedMember.Id, "removing",
                removeVolume: true, keepTombstone: true, ct);
            return Result.Failed(ensured.Error!);
        }

        // Гейт пароля (задача 8, g §3 / 05 §2 / a-membership A5): ПЕРЕД promote —
        // выдать пароль <name> + подтвердить доставку (HTTP 200 =
        // PASSWORD_CONFIRMED) в бюджете NodeBootSec. Managed до promote — learner
        // (KV-RPC отвергаются 503), поэтому instances-ключ и проверка кредов
        // агентом появятся после promote (voter). Успех → promote; исчерпание
        // бюджета → ошибка тика (откат члена — контейнер без пароля в контур не
        // вводим). Прогресс-отметки итераций ожидания (ILoopProgress) — чтобы
        // watchdog не снёс reconcile лидера в законном бюджете NodeBootSec.
        var delivered = await passwordDelivery.DeliverAndConfirmAsync(nodeName, progress, ct);
        if (!delivered.IsSuccess)
        {
            await RemoveAsync(nodeName, nodeId, addedMember.Id, "removing",
                removeVolume: true, keepTombstone: true, ct);
            return Result.Failed(delivered.Error!);
        }

        var promoted = await PromoteAsync(new ManagedMember(nodeName, nodeId, 0, addedMember), ct);
        if (!promoted.IsSuccess)
            return promoted; // transient: promote-ретраи тиками (PROVISIONING)
        // Фаза done пишется в TryCompletePromotionAsync только после
        // канонического RUNNING (a-membership.md:144–146); до активации серта
        // агентом операция add ещё не завершена.
        if (promoted.Value)
            LastStructuralOp = "add";
        return Result.Success();
    }

    // Takeover-доводка PROVISIONING-узла (arch/etcdnode/05-membership.md):
    // running-контейнер — пароль/promote; положительно остановленный/отсутствующий
    // не-лидер — полная замена (RemoveAsync с tombstone, новый узел только следующим
    // тиком); лидер или неопределённый лидер — Failed без удаления; слепая
    // инспекция — Failed без действий. Тот же узел НЕ поднимается EnsureNodeAsync.
    private async Task<Result> ResumeAsync(ManagedMember member, CancellationToken ct)
    {
        var inspect = await driver.InspectNodeAsync(member.Name, ct);
        if (!inspect.IsSuccess)
            return Result.Failed(inspect.Error!);
        if (inspect.Value is not { Running: true })
        {
            var status = await StatusFailoverAsync(ct);
            if (!status.IsSuccess)
                return Result.Failed(status.Error!);
            var leader = status.Value.LeaderMemberId;
            if (leader is null || member.Member.Id == leader)
                return Result.Failed(new ApplicationException(
                    $"{member.Name}: cannot replace etcd leader or with undefined leader"));
            // Бюджет NodeBootSec — только для promoted-узла, ожидающего
            // активации постоянного серта (a-membership.md A2, ../01-agent.md §4);
            // learner/ISSUE_FAILED заменяется немедленно следующим тиком
            // (a-membership.md:114–117).
            if (!member.Member.IsLearner)
            {
                var booting = await WithinNodeBootBudgetAsync(ct);
                if (!booting.IsSuccess)
                    return Result.Failed(booting.Error!);
                if (booting.Value)
                    return Result.Success();
            }
            return await RemoveAsync(member.Name, member.NodeId, member.Member.Id, "replacing",
                removeVolume: true, keepTombstone: true, ct);
        }

        // Гейт пароля (задача 8, a-membership A2 / enums §1): ПЕРЕД promote —
        // выдать пароль + подтвердить доставку (HTTP 200; бюджет NodeBootSec;
        // прогресс-отметки итераций — ILoopProgress); instances-ключ и проверка
        // кредов агентом — после promote (05 §2). Фаза password тика этот promote
        // НЕ гейтит (membership в тике исполняется раньше доставки пароля).
        var delivered = await passwordDelivery.DeliverAndConfirmAsync(member.Name, progress, ct);
        if (!delivered.IsSuccess)
            return Result.Failed(delivered.Error!);

        return await PromoteAsync(member, ct);
    }

    // Promote learner → voting: transient (not-in-sync, лидер/транспорт,
    // 408/429/5xx) — сохранить member/контейнер/тома, PROVISIONING, ретрай
    // следующим тиком; подтверждённое исчезновение члена (fresh is null) или
    // постоянный отказ etcd — откат RemoveAsync с tombstone REMOVING.
    // Result<bool>.Value — выполнено ли каноническое условие RUNNING (фаза done).
    private async Task<Result<bool>> PromoteAsync(ManagedMember member, CancellationToken ct)
    {
        // Факт по свежему составу: promote уже-voting члена etcd 3.5 отвергает
        // перманентно («can only promote a learner») — сверка ДО вызова
        // закрывает краш-окно (идемпотентность по факту).
        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result<bool>.Failed(members.Error!);
        var fresh = members.Value.FirstOrDefault(m => m.Id == member.Member.Id);
        if (fresh is null)
            return await RollbackAsync(ct);
        if (!fresh.IsLearner)
        {
            return await TryCompletePromotionAsync(member, ct);
        }

        await journal.WriteAsync(Op, "promoting", claims.InstanceId, null, ct);
        var promoted = await MemberPromoteAsync(member.Member.Id, ct);
        if (!promoted.IsSuccess)
            return await RollbackOrTransientAsync(promoted.Error!, ct);
        LastStructuralOp = "promote";
        return await TryCompletePromotionAsync(member, ct);

        async Task<Result<bool>> RollbackAsync(CancellationToken token)
            => AsCompleted(await RemoveAsync(member.Name, member.NodeId, member.Member.Id, "removing",
                removeVolume: true, keepTombstone: true, token));

        // Transient-ошибка promote/опроса состава сохраняет learner и контейнер;
        // постоянный отказ etcd — терминальное условие отката (§2).
        async Task<Result<bool>> RollbackOrTransientAsync(Exception error, CancellationToken token)
            => IsTransientMemberError(error)
                ? Result<bool>.Failed(error)
                : AsCompleted(await RemoveAsync(member.Name, member.NodeId, member.Member.Id, "removing",
                    removeVolume: true, keepTombstone: true, token));

        static Result<bool> AsCompleted(Result removed)
            => removed.IsSuccess ? Result<bool>.Success(false) : Result<bool>.Failed(removed.Error!);
    }

    // Каноническое условие RUNNING (arch/etcdnode/processes/a-membership.md:144–146,
    // ../01-agent.md §4, processes/l-etcdnode-server-cert.md §2 APPLIED):
    // voting-член + /etcd/instances/<name> (агент подтвердил креды и переключился
    // на постоянный серт) + /etcd/api/<name> с cert_thumbprint == отпечатку
    // /workers/api_tls/servers/etcdnode/<name>. До этого узел остаётся
    // PROVISIONING, повторная проверка — следующим тиком ResumeAsync.
    private async Task<Result<bool>> TryCompletePromotionAsync(ManagedMember member, CancellationToken ct)
    {
        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result<bool>.Failed(members.Error!);
        var fresh = members.Value.FirstOrDefault(m => m.Id == member.Member.Id);
        if (fresh is null || fresh.IsLearner)
            return Result<bool>.Failed(new ApplicationException(
                $"{member.Name}: promoted member is missing or still a learner"));

        var instances = await GetFailoverAsync(EtcdDomainKeys.InstancesPrefix + member.Name, ct);
        if (!instances.IsSuccess)
            return Result<bool>.Failed(instances.Error!);
        if (instances.Value is null)
            return Result<bool>.Success(false);

        var certRead = await GetFailoverAsync(EtcdDomainKeys.NodeServerCertKey(member.Name), ct);
        if (!certRead.IsSuccess)
            return Result<bool>.Failed(certRead.Error!);
        var cert = certRead.Value is { } certKv ? ApiTlsJson.ParseWorkerServer(certKv.Value) : null;
        if (cert is null)
            return Result<bool>.Success(false);
        string certThumb;
        try
        {
            certThumb = ApiTlsValidator.Thumbprint(cert.CertPem);
        }
        catch (CryptographicException)
        {
            return Result<bool>.Success(false);
        }

        var apiRead = await GetFailoverAsync(EtcdDomainKeys.ApiPrefix + member.Name, ct);
        if (!apiRead.IsSuccess)
            return Result<bool>.Failed(apiRead.Error!);
        if (!DiscoveryThumbMatches(apiRead.Value?.Value, certThumb))
            return Result<bool>.Success(false);

        var put = await PutFailoverAsync(
            EtcdDomainKeys.StateKey(member.NodeId), $"\"{ManagedNodeStates.Running}\"", ct);
        if (!put.IsSuccess)
            return Result<bool>.Failed(put.Error!);
        await journal.WriteAsync(Op, "done", claims.InstanceId, null, ct);
        LastStructuralOp = "promote";
        return Result<bool>.Success(true);
    }

    private static bool DiscoveryThumbMatches(string? apiJson, string certThumb)
    {
        if (string.IsNullOrEmpty(apiJson))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(apiJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("cert_thumbprint", out var prop)
                || prop.ValueKind != JsonValueKind.String)
                return false;
            var discovered = prop.GetString();
            return !string.IsNullOrEmpty(discovered)
                && string.Equals(discovered, certThumb, StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Окно загрузки берётся только из факта этого promote (op="membership",
    // phase="promoting" в существующем /etcd/work) и существующего бюджета
    // NodeBootSec: посторонние записи общего журнала не сбрасывают отсчёт.
    private async Task<Result<bool>> WithinNodeBootBudgetAsync(CancellationToken ct)
    {
        var journalRead = await GetFailoverAsync(EtcdWorkJournal.Key, ct);
        if (!journalRead.IsSuccess)
            return Result<bool>.Failed(journalRead.Error!);
        if (journalRead.Value is not { } kv)
            return Result<bool>.Success(false);
        try
        {
            using var doc = JsonDocument.Parse(kv.Value);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("op", out var op)
                && op.ValueKind == JsonValueKind.String
                && string.Equals(op.GetString(), Op, StringComparison.Ordinal)
                && doc.RootElement.TryGetProperty("phase", out var phase)
                && phase.ValueKind == JsonValueKind.String
                && string.Equals(phase.GetString(), "promoting", StringComparison.Ordinal)
                && doc.RootElement.TryGetProperty("updated_unix", out var updated)
                && updated.ValueKind == JsonValueKind.Number
                && updated.TryGetInt64(out var unix))
            {
                return Result<bool>.Success(
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unix < Math.Max(1, options.NodeBootSec));
            }
        }
        catch (JsonException)
        {
            // Нет факта promoting-фазы — A2 разрешает замену.
        }
        return Result<bool>.Success(false);
    }

    // Вывод члена + снос контейнера/атрибутированных томов + состояние ключей
    // (keepTombstone: true — state=REMOVING без CleanupKeysAsync, все три ключа
    // сохраняются до успешного нового члена; false — CleanupKeysAsync удаляет
    // state, placed_on и used сразу). Идемпотентно по факту:
    // «member not found» (EtcdHttpException.Body) считается вывод состоявшимся;
    // transient и permanent отказы — Failed без удаления ресурсов/ключей.
    private async Task<Result> RemoveAsync(
        string nodeName, string nodeId, ulong memberId,
        string phase, bool removeVolume, bool keepTombstone, CancellationToken ct,
        IReadOnlyList<EtcdNodesParser.UsedName>? used = null)
    {
        await journal.WriteAsync(Op, phase, claims.InstanceId, null, ct);

        var removed = await MemberRemoveAsync(memberId, ct);
        if (!removed.IsSuccess)
        {
            if (!IsMemberAbsentError(removed.Error!))
                return Result.Failed(removed.Error!);
        }

        var node = await driver.RemoveNodeAsync(nodeName, removeVolume, ct);
        if (!node.IsSuccess)
            return Result.Failed(node.Error!);

        if (keepTombstone)
        {
            var put = await PutFailoverAsync(
                EtcdDomainKeys.StateKey(nodeId), $"\"{ManagedNodeStates.Removing}\"", ct);
            if (!put.IsSuccess)
                return Result.Failed(put.Error!);
        }
        else
        {
            IReadOnlyList<EtcdNodesParser.UsedName> usedForCleanup;
            if (used is not null)
                usedForCleanup = used;
            else
            {
                var fresh = await ReadUsedAsync(ct);
                if (!fresh.IsSuccess)
                    return Result.Failed(fresh.Error!);
                usedForCleanup = fresh.Value;
            }
            var cleaned = await CleanupKeysAsync(nodeId, usedForCleanup, ct);
            if (!cleaned.IsSuccess)
                return cleaned;
        }

        await journal.WriteAsync(Op, "done", claims.InstanceId, null, ct);
        LastStructuralOp = "remove";
        return Result.Success();
    }

    // «member not found» — подтверждённое отсутствие члена (идемпотентный вывод).
    private static bool IsMemberAbsentError(Exception error)
        => error is EtcdHttpException http
           && http.Body.Contains("member not found", StringComparison.OrdinalIgnoreCase);

    // Transient: любая не-HTTP ошибка (транспорт/таймаут/резолв лидера),
    // EtcdHttpException 408/429/5xx (кроме «member not found») и ответ etcd об
    // отстающем learner при promote — «not-in-sync» либо фактический текст
    // etcd 3.5.21 «can only promote a learner member which is in sync with
    // leader» (статус не ограничивает, в т.ч. HTTP 400); прочий 4xx —
    // постоянный отказ etcd.
    private static bool IsTransientMemberError(Exception error)
        => error is not EtcdHttpException http
           || http.StatusCode is 408 or 429 or >= 500
           || http.Body.Contains("not-in-sync", StringComparison.OrdinalIgnoreCase)
           || http.Body.Contains("in sync with leader", StringComparison.OrdinalIgnoreCase);

    // Reconcile-чистка (takeover-доводка): /etcd/nodes/<n>/{state,placed_on},
    // /etcd/nodes/used/<name> (имя из used по <n>) и серт узла, у которых НЕТ
    // члена в составе и НЕТ активного/запущенного docker-объекта
    // (ListRunningNodeIdsAsync) — чистятся (краш-окно вывода не оставляет вечных
    // ключей); дополнительно удаляются осиротевшие серты СВОЕГО installation ID
    // без записи used. Состав и активные объекты — свежие, НА МОМЕНТ решения (A6).
    private async Task<Result> CleanupOrphanKeysAsync(
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes, CancellationToken ct)
    {
        // Fail-closed при отсутствии/невалидном installation ID (ср.
        // NodeSupervisor.OrphanCleanupAsync): без него EtcdContourMembers.Build
        // не отличает managed-членов от внешних и защита по docker-объектам
        // отключена — удаление любых ключей могло бы снести state/placed_on/used
        // живых узлов (00-etcd-contract.md §5, A6).
        if (options.InstallationId is null)
            return Result.Success();

        var range = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!range.IsSuccess)
            return Result.Failed(range.Error!);
        var used = EtcdNodesParser.ParseUsed(range.Value);

        var certs = await RangeFailoverAsync(EtcdDomainKeys.EtcdNodeServerCertsPrefix, ct);
        if (!certs.IsSuccess)
            return Result.Failed(certs.Error!);
        if (nodes.Count == 0 && used.Count == 0 && certs.Value.Count == 0)
            return Result.Success();

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var (fresh, _) = EtcdContourMembers.Build(members.Value, used, options.InstallationId);
        var memberNodeIds = fresh.Select(m => m.NodeId).ToHashSet(StringComparer.Ordinal);
        var memberNames = members.Value
            .Where(m => m.Name is { Length: > 0 })
            .Select(m => m.Name!)
            .ToHashSet(StringComparer.Ordinal);

        // Защищают ТОЛЬКО активные/запущенные объекты СВОЕГО installation ID
        // (Plain: running-контейнеры; Swarm: сервисы с running-таском);
        // чужой <i>, stopped/exited и одни тома — нет (A6).
        var running = await driver.ListRunningNodeIdsAsync(options.InstallationId.Value, ct);
        if (!running.IsSuccess)
            return Result.Failed(running.Error!);
        var runningNodeIds = running.Value.ToHashSet(StringComparer.Ordinal);

        var candidates = nodes.Select(n => n.NodeId)
            .Concat(used.Select(u => u.NodeId))
            .Where(n => n.Length > 0 && !memberNodeIds.Contains(n) && !runningNodeIds.Contains(n))
            .Distinct()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        foreach (var nodeId in candidates)
        {
            await journal.WriteAsync(Op, "cleanup-orphans", claims.InstanceId, null, ct);
            var cleaned = await CleanupKeysAsync(nodeId, used, ct);
            if (!cleaned.IsSuccess)
                return cleaned;
        }

        // Окно краша/утраченного used: серт своего installation ID без записи
        // used, без активного члена и без запущенного docker-объекта — сирота,
        // удаляется в той же фазе cleanup-orphans (00 §2, A6, l §4, spec §2.5).
        var usedNames = used.Select(u => u.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var kv in certs.Value)
        {
            var name = kv.Key[EtcdDomainKeys.EtcdNodeServerCertsPrefix.Length..];
            if (!EtcdNodeName.TryParse(name, out var parts)
                || parts.InstallationId != options.InstallationId.Value
                || usedNames.Contains(name)
                || memberNames.Contains(name)
                || runningNodeIds.Contains(parts.NodeId.ToString("x16", CultureInfo.InvariantCulture)))
                continue;
            await journal.WriteAsync(Op, "cleanup-orphans", claims.InstanceId, null, ct);
            var deleted = await DeleteFailoverAsync(kv.Key, ct);
            if (!deleted.IsSuccess)
                return Result.Failed(deleted.Error!);
        }

        return Result.Success();
    }

    private static Result<string> PlacementFailoverAsync(
        IReadOnlyList<string> swarmNodes, IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes)
        => PlacementPlanner.PickHost(
            swarmNodes,
            nodes.Where(n => n.PlacedOn is { Length: > 0 }).Select(n => n.PlacedOn!).ToList());

    private async Task<Result<IReadOnlyList<EtcdNodesParser.UsedName>>> ReadUsedAsync(CancellationToken ct)
    {
        var range = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        return range.IsSuccess
            ? Result<IReadOnlyList<EtcdNodesParser.UsedName>>.Success(EtcdNodesParser.ParseUsed(range.Value))
            : Result<IReadOnlyList<EtcdNodesParser.UsedName>>.Failed(range.Error!);
    }

    private async Task<Result> CleanupKeysAsync(
        string nodeId, IReadOnlyList<EtcdNodesParser.UsedName> used, CancellationToken ct)
    {
        // Серверный серт узла удаляется ПЕРЕД ключами ноды в той же точке
        // (00-etcd-contract.md §2, a-membership.md A4/A6, spec.md §2.5);
        // при tombstone REMOVING CleanupKeysAsync не вызывается. Отказ удаления
        // серта не даёт удалить ключи ноды — следующий тик повторит чистку целиком.
        foreach (var entry in used.Where(u => u.NodeId == nodeId))
        {
            var cert = await DeleteFailoverAsync(EtcdDomainKeys.NodeServerCertKey(entry.Name), ct);
            if (!cert.IsSuccess)
                return Result.Failed(cert.Error!);
        }
        var state = await DeleteFailoverAsync(EtcdDomainKeys.StateKey(nodeId), ct);
        if (!state.IsSuccess)
            return Result.Failed(state.Error!);
        var placed = await DeleteFailoverAsync(EtcdDomainKeys.PlacedOnKey(nodeId), ct);
        if (!placed.IsSuccess)
            return Result.Failed(placed.Error!);
        foreach (var entry in used.Where(u => u.NodeId == nodeId))
        {
            var usedKey = await DeleteFailoverAsync(EtcdDomainKeys.UsedNameKey(entry.Name), ct);
            if (!usedKey.IsSuccess)
                return Result.Failed(usedKey.Error!);
        }
        return Result.Success();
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

    // Мутирующие member-RPC (add learner/remove/promote) — только на клиентский
    // URL лидера etcd (05-membership.md §6). Причина: etcd v3.5.21 при
    // включённом auth теряет контекст аутентификации при peer-переадресации
    // promote с follower'а на лидера по peer-каналу («auth: user name is
    // empty») — promote через follower отвергается; add/remove идут через
    // Raft-предложение и через follower работоспособны. По решению проекта все
    // три мутирующих member-RPC адресуются клиентскому URL лидера etcd
    // единообразно, без fallback на localhost.
    // Чтения (status/member list/KV) — по-прежнему с localhost своего узла.
    private async Task<Result<T>> MemberMutationAsync<T>(
        Func<string, CancellationToken, Task<Result<T>>> call, CancellationToken ct)
    {
        var leader = await LeaderEndpointAsync(ct);
        if (!leader.IsSuccess)
            return Result<T>.Failed(leader.Error!);
        return await call(leader.Value, ct);
    }

    private async Task<Result> MemberMutationAsync(
        Func<string, CancellationToken, Task<Result>> call, CancellationToken ct)
    {
        var leader = await LeaderEndpointAsync(ct);
        if (!leader.IsSuccess)
            return Result.Failed(leader.Error!);
        return await call(leader.Value, ct);
    }

    private Task<Result> MemberRemoveAsync(ulong memberId, CancellationToken ct)
        => MemberMutationAsync((e, c) => gateway.MemberRemoveAsync(e, memberId, c), ct);

    private Task<Result> MemberPromoteAsync(ulong memberId, CancellationToken ct)
        => MemberMutationAsync((e, c) => gateway.MemberPromoteAsync(e, memberId, c), ct);

    // Клиентский URL лидера etcd: LeaderMemberId из /v3/maintenance/status → член
    // member list → его ClientUrls[0] (непустой). Лидер не определён/недоступен
    // — transient-ошибка (повтор тиком), без fallback на localhost
    // (05-membership.md §6; общий резолвер EtcdLeaderEndpoint).
    private Task<Result<string>> LeaderEndpointAsync(CancellationToken ct)
        => EtcdLeaderEndpoint.ResolveAsync(gateway, endpoints, ct);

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

    private async Task<Result> PutFailoverAsync(string key, string value, CancellationToken ct)
    {
        Result last = default;
        foreach (var endpoint in endpoints)
        {
            var put = await gateway.PutAsync(endpoint, key, value, lease: null, ct);
            if (put.IsSuccess)
                return put;
            last = put;
        }

        return Result.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result<TxnResult>> TxnFailoverAsync(TxnRequest req, CancellationToken ct)
    {
        Result<TxnResult> last = default;
        foreach (var endpoint in endpoints)
        {
            var txn = await gateway.TxnAsync(endpoint, req, ct);
            if (txn.IsSuccess)
                return txn;
            last = txn;
        }

        return Result<TxnResult>.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    private async Task<Result> DeleteFailoverAsync(string key, CancellationToken ct)
    {
        Result last = default;
        foreach (var endpoint in endpoints)
        {
            var delete = await gateway.DeleteAsync(endpoint, key, prefix: false, ct);
            if (delete.IsSuccess)
                return delete;
            last = delete;
        }

        return Result.Failed(
            last.Error ?? new EtcdUnreachableException("etcd endpoints are not set"));
    }

    /// <summary>Есть ли начатая замена по свежему failover-ранжу /etcd/nodes/:
    /// tombstone REMOVING или PROVISIONING, включая записи used с NodeId
    /// такого узла (arch/etcdnode/08-operability.md §1, A2/A5/A6).</summary>
    public async Task<Result<bool>> HasActiveReplacementAsync(CancellationToken ct)
    {
        var range = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!range.IsSuccess)
            return Result<bool>.Failed(range.Error!);
        return Result<bool>.Success(MembershipDecisions.HasInProgressReplacement(
            EtcdNodesParser.Parse(range.Value),
            EtcdNodesParser.ParseUsed(range.Value)));
    }

    /// <summary>Точка входа полной замены выбранного managed-члена для ротации
    /// сертов (план этапа 2 Задача 3, spec.md §4.2): по свежим фактам
    /// used/member list/state, не лидер и без уже активной замены.
    /// Переиспользует RemoveAsync(..., "replacing", removeVolume:true,
    /// keepTombstone:true) — нового типа мутации нет.</summary>
    public async Task<Result> ReplaceNamedAsync(string nodeName, CancellationToken ct)
    {
        LastStructuralOp = null;
        var status = await StatusFailoverAsync(ct);
        if (!status.IsSuccess)
            return Result.Failed(status.Error!);
        if (status.Value.LeaderMemberId is not { } leaderId)
            return Result.Failed(new ApplicationException("etcd leader is not known"));

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!nodesRange.IsSuccess)
            return Result.Failed(nodesRange.Error!);
        var nodes = EtcdNodesParser.Parse(nodesRange.Value);
        var used = EtcdNodesParser.ParseUsed(nodesRange.Value);

        var usedEntry = used.FirstOrDefault(u => string.Equals(u.Name, nodeName, StringComparison.Ordinal));
        if (usedEntry is null)
            return Result.Failed(new ApplicationException($"node {nodeName} is not in /etcd/nodes/used/"));
        var member = members.Value.FirstOrDefault(m => string.Equals(m.Name, nodeName, StringComparison.Ordinal));
        if (member is null)
            return Result.Failed(new ApplicationException($"member {nodeName} is not in member list"));
        if (member.Id == leaderId)
            return Result.Failed(new ApplicationException($"etcd leader {nodeName} cannot be replaced"));
        if (nodes.FirstOrDefault(n => n.NodeId == usedEntry.NodeId)?.State != ManagedNodeStates.Running)
            return Result.Failed(new ApplicationException($"node {nodeName} is not RUNNING"));
        if (MembershipDecisions.HasInProgressReplacement(nodes, used))
            return Result.Failed(new ApplicationException("replacement is already in progress"));

        var removed = await RemoveAsync(nodeName, usedEntry.NodeId, member.Id, "replacing",
            removeVolume: true, keepTombstone: true, ct);
        if (!removed.IsSuccess)
            return removed;
        LastStructuralOp = "replace";
        return Result.Success();
    }

    /// <summary>Ровно одно добавление managed-члена по свежим фактам для
    /// EtcdNodeWorkerImplementer.StartOneAsync (план stage-3 Task 5):
    /// PROVISIONING → ResumeAsync, недобор → AddAsync, иначе успех без действий.</summary>
    public async Task<Result> AddOneAsync(CancellationToken ct)
    {
        LastStructuralOp = null;
        var status = await StatusFailoverAsync(ct);
        if (!status.IsSuccess)
            return Result.Failed(status.Error!);
        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var configKv = await GetFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
        if (!configKv.IsSuccess)
            return Result.Failed(configKv.Error!);
        var config = configKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;
        if (config is null)
            return Result.Failed(new ApplicationException("/etcd/config is missing or invalid"));
        var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!nodesRange.IsSuccess)
            return Result.Failed(nodesRange.Error!);
        var nodes = EtcdNodesParser.Parse(nodesRange.Value);
        var used = EtcdNodesParser.ParseUsed(nodesRange.Value);
        var (managed, _) = EtcdContourMembers.Build(members.Value, used, options.InstallationId);

        var inProgress = managed.FirstOrDefault(m =>
            nodes.FirstOrDefault(n => n.NodeId == m.NodeId) is { State: not null } node
            && node.State == ManagedNodeStates.Provisioning);
        if (inProgress is { } resuming)
            return await ResumeAsync(resuming, ct);
        if (managed.Count < config.Nodes)
            return await AddAsync(members.Value, used, nodes, ct);
        return Result.Success();
    }

    /// <summary>Ровно одно удаление managed-члена по свежим фактам для
    /// EtcdNodeWorkerImplementer.StopOneAsync (план stage-3 Task 5): кворум-гвард
    /// и PickRemoveCandidate, возвращает имя удалённого экземпляра либо null.</summary>
    public async Task<Result<string?>> RemoveOneAsync(CancellationToken ct)
    {
        LastStructuralOp = null;
        var status = await StatusFailoverAsync(ct);
        if (!status.IsSuccess)
            return Result<string?>.Failed(status.Error!);
        var leaderId = status.Value.LeaderMemberId;
        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result<string?>.Failed(members.Error!);
        var configKv = await GetFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
        if (!configKv.IsSuccess)
            return Result<string?>.Failed(configKv.Error!);
        var config = configKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;
        if (config is null)
            return Result<string?>.Failed(new ApplicationException("/etcd/config is missing or invalid"));
        var nodesRange = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        if (!nodesRange.IsSuccess)
            return Result<string?>.Failed(nodesRange.Error!);
        var nodes = EtcdNodesParser.Parse(nodesRange.Value);
        var used = EtcdNodesParser.ParseUsed(nodesRange.Value);
        var (managed, external) = EtcdContourMembers.Build(members.Value, used, options.InstallationId);

        if (managed.Count > config.Nodes)
        {
            var candidate = MembershipDecisions.PickRemoveCandidate(managed, leaderId);
            if (candidate is { } over
                && MembershipDecisions.QuorumRemoveGuard(managed.Count + external.Count - 1))
            {
                var removed = await RemoveAsync(over.Name, over.NodeId, over.Member.Id, "removing",
                    removeVolume: true, keepTombstone: false, ct, used);
                if (!removed.IsSuccess)
                    return Result<string?>.Failed(removed.Error!);
                return Result<string?>.Success(over.Name);
            }
        }

        return Result<string?>.Success(null);
    }
}
