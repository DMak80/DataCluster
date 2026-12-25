using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Доводка состава managed-узлов etcd (arch/etcdnode/05-membership.md): недобор
/// декларации /etcd/config → add-learner → provision → promote; перебор →
/// вывод старейшего не-лидера (кворум-гвард ≥3 после вывода); полная замена
/// члена (Q1-a): member remove → tombstone REMOVING → новый learner с новым
/// member-ID и следующим k → новый контейнер и новые тома → promote. Каждый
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
    ILoopProgress? progress = null)
{
    private const string Op = "membership";

    /// <summary>Тик доводки (только лидер ReconcileLoop): deadFacts —
    /// наблюдения supervisor. Возвращает transient-Failed —
    /// следующий тик продолжает.</summary>
    public async Task<Result> TickAsync(
        IReadOnlyList<ManagedDeadFact> deadFacts, CancellationToken ct)
    {
        // Кворум-гейт цикла: без лидера состав не трогаем (наблюдение кластером).
        var status = await StatusFailoverAsync(ct);
        if (!status.IsSuccess)
            return Result.Failed(status.Error!);
        var leaderId = status.Value.LeaderMemberId;

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var (managed, external) = EtcdContourMembers.Build(members.Value);

        // Декларация: нет/битая — только наблюдение (надзор без структурных).
        var configKv = await GetFailoverAsync(EtcdDomainKeys.ConfigKey, ct);
        if (!configKv.IsSuccess)
            return Result.Failed(configKv.Error!);
        var config = configKv.Value is { } kv ? EtcdConfigJson.Parse(kv.Value) : null;
        if (config is null)
            return Result.Success();

        var nodes = await ReadNodesAsync(ct);

        // In-progress resume: PROVISIONING-узел с членом — доводим контейнер
        // (краш-окно могло оставить узел без него), затем promote (member
        // добавлен — promote ретраится тиками до синхронизации).
        var inProgress = managed.FirstOrDefault(m =>
            nodes.FirstOrDefault(n => n.K == m.K) is { State: not null } node
            && node.State == ManagedNodeStates.Provisioning);
        if (inProgress is { } resuming)
            return await ResumeAsync(resuming, ct);

        // Полная замена (Q1-a): DetectDeadReplacement требует известного лидера,
        // не-лидера и успешной инспекции docker; положительно остановленный/отсутствующий
        // — немедленно, running + health-молчание — после NodeDeadSec. Старый
        // member выводится, контейнер и атрибутированные тома удаляются, state
        // сохраняется как tombstone REMOVING; новый k добав следующим тиком.
        // Гейт здорового кворума цикла — лидер жив; ≥3-гвард перебора к
        // замене НЕ применяется: замена сохраняет итоговый состав, окно с
        // меньшим числом voting в 3-членном контуре — принятый риск R1
        // (мёртвый член не голосует, arch/etcdnode/05-membership.md).
        var dead = MembershipDecisions.DetectDeadReplacement(
            deadFacts, options.NodeDeadSec, leaderId,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (dead is { } replacing)
            return await RemoveAsync(replacing.K, replacing.Member.Id, "replacing",
                removeVolume: true, keepTombstone: true, ct);

        // Перебор: вывод старейшего не-лидера под кворум-гвардом (итог =
        // managed + внешние − выводимый ≥ 3, arch/etcdnode/07-api.md §1).
        if (managed.Count > config.Nodes)
        {
            var candidate = MembershipDecisions.PickRemoveCandidate(managed, leaderId);
            if (candidate is { } over
                && MembershipDecisions.QuorumRemoveGuard(managed.Count + external.Count - 1))
                return await RemoveAsync(over.K, over.Member.Id, "removing",
                    removeVolume: true, keepTombstone: false, ct);
        }

        // Недобор: доводим состав до декларации (add-learner → provision →
        // promote; promote-in-sync — уже этим же вызовом).
        if (managed.Count < config.Nodes)
            return await AddAsync(members.Value, managed, nodes, ct);

        // Состав сошёлся — reconcile-чистка осиротевших ключей (takeover-
        // доводка): листы /etcd/nodes/<k>/* без члена в составе и без
        // docker-объекта — краш-окно вывода не оставляет вечных ключей.
        return await CleanupOrphanKeysAsync(nodes, ct);
    }

    private async Task<Result> AddAsync(
        IReadOnlyList<DataCluster.Shared.Etcd.Client.EtcdMember> allMembers,
        IReadOnlyList<ManagedMember> managed,
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes, CancellationToken ct)
    {
        var k = MembershipDecisions.NextNumber(
            managed.Select(m => m.K).Concat(nodes.Select(n => n.K)).ToList());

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

        // Листы узла (до member-add: узел виден в домене с самого начала);
        // отказ записи — transient-отказ тика (иначе узел застрял бы в
        // NOT_INITIALIZED: resume матчит только PROVISIONING).
        var statePut = await PutFailoverAsync(EtcdDomainKeys.StateKey(k), $"\"{ManagedNodeStates.NotInitialized}\"", ct);
        if (!statePut.IsSuccess)
            return Result.Failed(statePut.Error!);
        var placedPut = await PutFailoverAsync(EtcdDomainKeys.PlacedOnKey(k), $"\"{host}\"", ct);
        if (!placedPut.IsSuccess)
            return Result.Failed(placedPut.Error!);

        // Член: learner по peer-URL имени сети (детект-паттерн). Мутирующий
        // member-RPC — на клиентский URL лидера etcd (05-membership.md §6).
        var added = await MemberMutationAsync(
            (e, c) => gateway.MemberAddAsync(
                e, [$"http://etcd-node-{k}:2380"], isLearner: true, c), ct);
        if (!added.IsSuccess)
        {
            // Откат member-add: номер k не переиспользуется — state →
            // tombstone REMOVING без member remove, ключи НЕ удалять.
            await PutFailoverAsync(EtcdDomainKeys.StateKey(k), $"\"{ManagedNodeStates.Removing}\"", ct);
            return Result.Failed(added.Error!);
        }
        var addedMember = added.Value;

        var provisioningPut = await PutFailoverAsync(EtcdDomainKeys.StateKey(k), $"\"{ManagedNodeStates.Provisioning}\"", ct);
        if (!provisioningPut.IsSuccess)
            return Result.Failed(provisioningPut.Error!);

        // Контейнер (сеть контура, флаги EtcdNodeSpecBuilder, адресация —
        // имена сети); initial-cluster — полный состав для join (без него etcd
        // не может fetch cluster info при state=existing).
        var initialCluster = EtcdNodeSpecBuilder.InitialCluster(allMembers, k);
        var (hasMaterial, cmd, env) = EtcdNodeSpecBuilder.Build(k, options, initialCluster);
        if (!hasMaterial)
        {
            // Нет API TLS-материала (задача 7) — контейнер не стартует API;
            // transient: узел остаётся PROVISIONING, тик доводки (ResumeAsync)
            // повторит следующим (ApiTlsProcess перевыпустит ключ).
            return Result.Failed(new InvalidOperationException(
                $"API TLS material is not available for etcd-node-{k} — retry next tick"));
        }
        var spec = new EtcdNodeSpec(
            k, host, options.Image, cmd, env, options.Network);
        var ensured = await provisioner.EnsureNodeAsync(spec, ct);
        if (!ensured.IsSuccess)
        {
            // Терминальный отказ контейнера: откат члена + контейнера/атрибутированных
            // томов, tombstone REMOVING; retry следующим тиком новым k.
            await RemoveAsync(k, addedMember.Id, "removing", removeVolume: true, keepTombstone: true, ct);
            return Result.Failed(ensured.Error!);
        }

        // Гейт пароля (задача 8, g §3 / 05 §2 / a-membership A5): ПЕРЕД promote —
        // выдать пароль etcd-node-<k> + подтвердить доставку (HTTP 200 =
        // PASSWORD_CONFIRMED) в бюджете NodeBootSec. Managed до promote — learner
        // (KV-RPC отвергаются 503), поэтому instances-ключ и проверка кредов
        // агентом появятся после promote (voter). Успех → promote; исчерпание
        // бюджета → ошибка тика (откат члена — контейнер без пароля в контур не
        // вводим). Прогресс-отметки итераций ожидания (ILoopProgress) — чтобы
        // watchdog не снёс reconcile лидера в законном бюджете NodeBootSec.
        var delivered = await passwordDelivery.DeliverAndConfirmAsync(k, progress, ct);
        if (!delivered.IsSuccess)
        {
            await RemoveAsync(k, addedMember.Id, "removing", removeVolume: true, keepTombstone: true, ct);
            return Result.Failed(delivered.Error!);
        }

        var promoted = await PromoteAsync(new ManagedMember(k, addedMember), ct);
        if (!promoted.IsSuccess)
            return promoted; // transient: promote-ретраи тиками (PROVISIONING)

        await journal.WriteAsync(Op, "done", claims.InstanceId, null, ct);
        return Result.Success();
    }

    // Takeover-доводка PROVISIONING-узла (Q1-a, arch/etcdnode/05-membership.md):
    // running-контейнер — пароль/promote; положительно остановленный/отсутствующий
    // не-лидер — полная замена (RemoveAsync с tombstone, новый k только следующим
    // тиком); лидер или неопределённый лидер — Failed без удаления; слепая
    // инспекция — Failed без действий. Тот же k НЕ поднимается EnsureNodeAsync.
    private async Task<Result> ResumeAsync(ManagedMember member, CancellationToken ct)
    {
        var inspect = await driver.InspectNodeAsync(member.K, ct);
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
                    $"etcd-node-{member.K}: cannot replace etcd leader or with undefined leader"));
            return await RemoveAsync(member.K, member.Member.Id, "replacing",
                removeVolume: true, keepTombstone: true, ct);
        }

        // Гейт пароля (задача 8, a-membership A2 / enums §1): ПЕРЕД promote —
        // выдать пароль + подтвердить доставку (HTTP 200; бюджет NodeBootSec;
        // прогресс-отметки итераций — ILoopProgress); instances-ключ и проверка
        // кредов агентом — после promote (05 §2). Фаза password тика этот promote
        // НЕ гейтит (membership в тике исполняется раньше доставки пароля).
        var delivered = await passwordDelivery.DeliverAndConfirmAsync(member.K, progress, ct);
        if (!delivered.IsSuccess)
            return Result.Failed(delivered.Error!);

        return await PromoteAsync(member, ct);
    }

    // Promote learner → voting (Q1-a): transient (not-in-sync, лидер/транспорт,
    // 408/429/5xx) — сохранить member/контейнер/тома, PROVISIONING, ретрай
    // следующим тиком; подтверждённое исчезновение члена (fresh is null) или
    // постоянный отказ etcd — откат RemoveAsync с tombstone REMOVING.
    private async Task<Result> PromoteAsync(ManagedMember member, CancellationToken ct)
    {
        // Факт по свежему составу: promote уже-voting члена etcd 3.5 отвергает
        // перманентно («can only promote a learner») — сверка ДО вызова
        // закрывает краш-окно (идемпотентность по факту).
        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return await RollbackOrTransientAsync(members.Error!, ct);
        var fresh = members.Value.FirstOrDefault(m => m.Id == member.Member.Id);
        if (fresh is null)
            return await RollbackAsync(ct);
        if (!fresh.IsLearner)
        {
            var caughtUp = await PutFailoverAsync(
                EtcdDomainKeys.StateKey(member.K), $"\"{ManagedNodeStates.Running}\"", ct);
            if (!caughtUp.IsSuccess)
                return Result.Failed(caughtUp.Error!);
            await journal.WriteAsync(Op, "done", claims.InstanceId, null, ct);
            return Result.Success();
        }

        await journal.WriteAsync(Op, "promoting", claims.InstanceId, null, ct);
        var promoted = await MemberPromoteAsync(member.Member.Id, ct);
        if (!promoted.IsSuccess)
            return await RollbackOrTransientAsync(promoted.Error!, ct);
        var put = await PutFailoverAsync(
            EtcdDomainKeys.StateKey(member.K), $"\"{ManagedNodeStates.Running}\"", ct);
        if (!put.IsSuccess)
            return Result.Failed(put.Error!); // transient: resume-ветка следующего тика допишет RUNNING
        return Result.Success();

        Task<Result> RollbackAsync(CancellationToken token)
            => RemoveAsync(member.K, member.Member.Id, "removing",
                removeVolume: true, keepTombstone: true, token);

        // Transient-ошибка promote/опроса состава сохраняет learner и контейнер;
        // постоянный отказ etcd — терминальное условие отката (§2).
        Task<Result> RollbackOrTransientAsync(Exception error, CancellationToken token)
            => IsTransientMemberError(error)
                ? Task.FromResult(Result.Failed(error))
                : RemoveAsync(member.K, member.Member.Id, "removing",
                    removeVolume: true, keepTombstone: true, token);
    }

    // Вывод члена + снос контейнера/атрибутированных томов + состояние ключей
    // (keepTombstone: true — state=REMOVING без CleanupKeysAsync; false —
    // прежняя CleanupKeysAsync только для перебора). Идемпотентно по факту:
    // «member not found» (EtcdHttpException.Body) считается вывод состоявшимся;
    // transient и permanent отказы — Failed без удаления ресурсов/ключей.
    private async Task<Result> RemoveAsync(
        int k, ulong memberId, string phase, bool removeVolume, bool keepTombstone, CancellationToken ct)
    {
        await journal.WriteAsync(Op, phase, claims.InstanceId, null, ct);

        var removed = await MemberRemoveAsync(memberId, ct);
        if (!removed.IsSuccess)
        {
            if (!IsMemberAbsentError(removed.Error!))
                return Result.Failed(removed.Error!);
        }

        var node = await driver.RemoveNodeAsync(k, removeVolume, ct);
        if (!node.IsSuccess)
            return Result.Failed(node.Error!);

        if (keepTombstone)
        {
            var put = await PutFailoverAsync(
                EtcdDomainKeys.StateKey(k), $"\"{ManagedNodeStates.Removing}\"", ct);
            if (!put.IsSuccess)
                return Result.Failed(put.Error!);
        }
        else
        {
            await CleanupKeysAsync(k, ct);
        }

        await journal.WriteAsync(Op, "done", claims.InstanceId, null, ct);
        return Result.Success();
    }

    // «member not found» — подтверждённое отсутствие члена (идемпотентный вывод).
    private static bool IsMemberAbsentError(Exception error)
        => error is EtcdHttpException http
           && http.Body.Contains("member not found", StringComparison.OrdinalIgnoreCase);

    // Transient: любая не-HTTP ошибка (транспорт/таймаут/резолв лидера) и
    // EtcdHttpException 408/429/5xx (кроме «member not found»); прочий 4xx —
    // постоянный отказ etcd.
    private static bool IsTransientMemberError(Exception error)
        => error is not EtcdHttpException http
           || http.StatusCode is 408 or 429 or >= 500;

    // Reconcile-чистка (takeover-доводка): листы /etcd/nodes/<k>/*, у которых
    // НЕТ члена в составе и НЕТ docker-объекта — чистятся (краш-окно вывода —
    // после member-remove до чистки ключей — больше не оставляет вечных
    // ключей). Состав и docker-объекты — свежие, НА МОМЕНТ решения (снимок
    // начала тика мог устареть).
    private async Task<Result> CleanupOrphanKeysAsync(
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes, CancellationToken ct)
    {
        if (nodes.Count == 0)
            return Result.Success();

        var members = await MemberListFailoverAsync(ct);
        if (!members.IsSuccess)
            return Result.Failed(members.Error!);
        var (fresh, _) = EtcdContourMembers.Build(members.Value);
        var memberKs = fresh.Select(m => m.K).ToHashSet();

        var objects = await driver.ListNodeObjectsAsync(ct);
        if (!objects.IsSuccess)
            return Result.Failed(objects.Error!);
        var dockerKs = objects.Value
            .Select(ParseNodeK)
            .ToHashSet();

        var candidates = nodes.Select(n => n.K)
            .Where(k => !memberKs.Contains(k) && !dockerKs.Contains(k))
            .Distinct()
            .OrderBy(k => k)
            .ToList();
        foreach (var k in candidates)
        {
            await journal.WriteAsync(Op, "cleanup-orphans", claims.InstanceId, null, ct);
            await CleanupKeysAsync(k, ct);
        }

        return Result.Success();
    }

    // etcd-node-<k> | etcd-node-<k>-data | etcd-node-<k>-snapshots → k.
    private static int ParseNodeK(string name)
    {
        if (!name.StartsWith("etcd-node-", StringComparison.Ordinal))
            return 0;
        var suffix = name["etcd-node-".Length..];
        var kPart = suffix.EndsWith("-data", StringComparison.Ordinal)
            ? suffix[..^5]
            : suffix.EndsWith("-snapshots", StringComparison.Ordinal) ? suffix[..^10] : suffix;
        return int.TryParse(kPart, out var k) && k > 0 ? k : 0;
    }

    private static Result<string> PlacementFailoverAsync(
        IReadOnlyList<string> swarmNodes, IReadOnlyList<EtcdNodesParser.ManagedNodeState> nodes)
        => PlacementPlanner.PickHost(
            swarmNodes,
            nodes.Where(n => n.PlacedOn is { Length: > 0 }).Select(n => n.PlacedOn!).ToList());

    private async Task<IReadOnlyList<EtcdNodesParser.ManagedNodeState>> ReadNodesAsync(CancellationToken ct)
    {
        var range = await RangeFailoverAsync(EtcdDomainKeys.NodesPrefix, ct);
        return range.IsSuccess ? EtcdNodesParser.Parse(range.Value) : [];
    }

    private async Task CleanupKeysAsync(int k, CancellationToken ct)
    {
        await DeleteFailoverAsync(EtcdDomainKeys.StateKey(k), ct);
        await DeleteFailoverAsync(EtcdDomainKeys.PlacedOnKey(k), ct);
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
}
