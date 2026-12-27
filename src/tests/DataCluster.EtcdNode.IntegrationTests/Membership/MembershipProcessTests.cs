using System.Text;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.IntegrationTests.Docker;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Membership;

// Ядро приёмки состава §7.2 (arch/etcdnode/05-membership.md): доводка nodes=N на живом контуре
// (seed внешним членом, managed-узлы контейнерами docker-хоста рига в сети
// сценария); rolling-вывод под кворум-гвардом; авто-замена мёртвого узла;
// orphan-cleanup. Каждый кейс полностью чистит свои контейнеры/тома/ключи.
[Collection(EtcdMembershipCollection.Name)]
public sealed class MembershipProcessTests(EtcdMembershipEnvironment env)
{
    private sealed record Rig(
        MembershipProcess Membership,
        NodeSupervisor Supervisor,
        PlainEtcdNodeDriver Driver,
        EtcdProvisioningOptions Options,
        ClaimStore Claims,
        RecordingPasswordDelivery Delivery);

    // Тест-двойк гейта доставки пароля (задачи 8/9): риг membership не тестирует
    // саму доставку (реальный путь — лидер → API managed-агента — из тест-хост-
    // процесса недостижим: EtcdNodeSpec без host-портов, хост не резолвит DNS
    // docker-сети; реальный auth-путь покрыт фикстурами-агентами и
    // PasswordEndpointTests) — фиксирует вызовы доставки, гейт пропускает
    // поток (успех), promote идёт как прежде; fail=true — отказ (отложенный
    // тест «AddAsync — бюджет и откат», задача 8).
    private sealed class RecordingPasswordDelivery(bool fail = false) : IEtcdNodePasswordDelivery
    {
        public List<string> Delivered { get; } = [];

        public Task<Result> DeliverAndConfirmAsync(string nodeName, ILoopProgress? progress, CancellationToken ct)
        {
            Delivered.Add(nodeName);
            return Task.FromResult(fail
                ? Result.Failed(new ApplicationException($"{nodeName}: delivery failed (test double)"))
                : Result.Success());
        }

        public Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    private Rig NewRig(int nodeDeadSec = 6, bool passwordDeliveryFails = false)
    {
        var apiCa = Api.TestPki.GenerateCa("etcdnode-member-it");
        var (apiCert, apiKey) = Api.TestPki.IssueCertificate(apiCa.CaPem, apiCa.CaKeyPem, "etcd-node-it",
            "etcdnode", "etcd-seed", "localhost", "host.docker.internal");
        // Внутренний клиентский серт CN etcdnode (задача 9 п.5): материал
        // ApiTlsMaterial — созданный агент получает TLS-env задачи 7
        // (EtcdNodeSpecBuilder: ровно 7 ключей 01 §3; без материала Build
        // отклоняет тик и состав не сходится).
        var (nodeClientCert, nodeClientKey) =
            Api.TestPki.IssueCertificate(apiCa.CaPem, apiCa.CaKeyPem, "etcdnode");
        var agentEnv = new Dictionary<string, string>
        {
            ["ETCDNODE_ROLE"] = "external", // EtcdNodeSpecBuilder перезапишет на managed
            ["ETCDNODE_NODE_NAME"] = "etcd-node-template",
            ["ETCDNODE_API_ADVERTISE_URL"] = "https://etcd-node-template:8080",
            ["ETCDNODE_API_TLS_CERT"] = apiCert,
            ["ETCDNODE_API_TLS_KEY"] = apiKey,
            ["ETCDNODE_API_TLS_CLIENT_CA"] = apiCa.CaPem,
            ["ETCDNODE_DOCKER__MODE"] = "Plain",
            ["ETCDNODE_DOCKER__HOSTS__0__NAME"] = "local",
            ["ETCDNODE_DOCKER__HOSTS__0__ENDPOINT"] = "unix:///var/run/docker.sock",
            ["ETCDNODE_DOCKER__NETWORK"] = env.NetworkName,
            ["ETCDNODE_DOCKER__IMAGES__ETCD_NODE"] = BranchImageTag.Image("datacluster/etcdnode"),
            ["ETCDNODE_THRESHOLDS__NODE_BOOT_SEC"] = "60",
            ["ETCDNODE_THRESHOLDS__NODE_DEAD_SEC"] = nodeDeadSec.ToString(),
            ["ETCDNODE_THRESHOLDS__HEALTH_INTERVAL_SEC"] = "1",
            ["ETCDNODE_LOOPS__SCAN_INTERVAL_SEC"] = "5",
            ["ETCDNODE_LOOPS__KEEPALIVE_SEC"] = "5",
            ["ETCDNODE_SNAPSHOTS__INTERVAL_MIN"] = "360",
            ["ETCDNODE_SNAPSHOTS__MIN_INTERVAL_SEC"] = "5",
            ["ETCDNODE_SNAPSHOTS__RETRY_INTERVAL_SEC"] = "300",
            ["ETCDNODE_SNAPSHOTS__TIMEOUT_SEC"] = "30",
            ["ETCDNODE_SNAPSHOTS__RETENTION_FILES"] = "3",
            ["ETCDNODE_SNAPSHOTS__RETENTION_OBJECTS"] = "3",
            ["ETCDNODE_SNAPSHOTS__MAINTENANCE_INTERVAL_MIN"] = "60",
        };
        var options = new EtcdProvisioningOptions(
            "Plain", env.NetworkName, BranchImageTag.Image("datacluster/etcdnode"), "local",
            60, nodeDeadSec, 1, agentEnv,
            new ApiTlsMaterial(apiCert, apiKey, apiCa.CaPem, nodeClientCert, nodeClientKey));
        options.InstallationId = env.InstallationId;
        var driver = new PlainEtcdNodeDriver(
            [new HostEndpoint("local", "unix:///var/run/docker.sock")],
            new DataCluster.Shared.Docker.DockerEngineFactory());
        var journal = new EtcdWorkJournal(env.Gateway, [env.Endpoint]);
        var claims = new ClaimStore("/etcd", [env.Endpoint], env.Gateway, TimeProvider.System, instanceId: "it-rig");
        // Пробы — через пер-узловой фейк гейтвея (хост-процесс теста не
        // резолвит DNS docker-сети): живой узел → Success, мёртвый/нет → Failed;
        // штатные etcd-операции — рерайтер на endpoint риг-среды.
        var gateway = new RigGateway(env.Gateway, env.Endpoint, driver);
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        SeedSettingsAsync(env, options, apiCert, apiKey, apiCa.CaPem, apiCa.CaKeyPem).GetAwaiter().GetResult();
        var delivery = new RecordingPasswordDelivery(passwordDeliveryFails);
        var membership = new MembershipProcess(
            gateway, [env.Endpoint], journal, driver, provisioner, claims, options,
            delivery);
        var supervisor = new NodeSupervisor(
            gateway, [env.Endpoint], journal, driver, claims, options, TimeProvider.System);
        return new Rig(membership, supervisor, driver, options, claims, delivery);
    }

    private static async Task DeclareAsync(EtcdMembershipEnvironment env, int nodes)
        => await env.Gateway.PutAsync(env.Endpoint, EtcdDomainKeys.ConfigKey,
            EtcdConfigJson.Serialize(nodes, DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            lease: null, TestContext.Current.CancellationToken);

    private static async Task<List<ManagedMember>> ManagedAsync(EtcdMembershipEnvironment env)
    {
        var ct = TestContext.Current.CancellationToken;
        var list = await env.Gateway.MemberListAsync(env.Endpoint, ct);
        list.IsSuccess.Should().BeTrue(list.Error?.Message);
        var (_, used) = await ReadNodesAsync(env);
        var (managed, _) = EtcdContourMembers.Build(list.Value, used, env.InstallationId);
        return [.. managed];
    }

    private bool IsOwnManagedName(string name)
        => EtcdNodeName.TryParse(name, out var parts) && parts.InstallationId == env.InstallationId;

    // Свежий срез /etcd/nodes/ за один тик: state/placed_on и реестр used.
    private static async Task<(IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes, IReadOnlyList<EtcdNodesParser.UsedName> Used)> ReadNodesAsync(
        EtcdMembershipEnvironment env)
    {
        var range = await env.Gateway.RangeAsync(
            env.Endpoint, EtcdDomainKeys.NodesPrefix, TestContext.Current.CancellationToken);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        var kvs = range.Value ?? [];
        return (EtcdNodesParser.Parse(kvs), EtcdNodesParser.ParseUsed(kvs));
    }

    // Ассерт удаления ключей выведенного узла: /etcd/nodes/<n>/{state,placed_on}
    // и /etcd/nodes/used/<name> (текущий реестр, решение №5).
    private static async Task AssertNodeKeysRemovedAsync(
        EtcdMembershipEnvironment env, string nodeId, string nodeName)
    {
        var (nodes, used) = await ReadNodesAsync(env);
        nodes.Should().NotContain(n => n.NodeId == nodeId,
            "state/placed_on of the removed member are cleaned up after the new member succeeds");
        used.Should().NotContain(u => u.Name == nodeName,
            "used name of the removed member is cleaned up together with its node keys");
    }

    // Цикл тиков состава до условия (бюджет секунд); каждый тик — как
    // ReconcileLoop лидера: надзор → доводка. Последние deadFacts/лидер +
    // история сэмплов тиков (managed/факты/state-листы/фаза журнала) —
    // в текст таймаута (телеметрия «почему доводка/замена не сошлись»).
    private static async Task RunUntilAsync(
        Rig rig, EtcdMembershipEnvironment env, Func<Task<bool>> done, int budgetSec, string because)
    {
        var ct = TestContext.Current.CancellationToken;
        await rig.Claims.StartAsync(ct);
        var lead = await rig.Claims.TryBecomeLeaderAsync(ct);
        lead.IsSuccess.Should().BeTrue();
        lead.Value.Should().BeTrue();
        var startedUtc = DateTimeOffset.UtcNow;
        var deadline = startedUtc.AddSeconds(budgetSec);
        string? lastError = null;
        string? lastTickView = null;
        Result<IReadOnlyList<ManagedDeadFact>>? lastFacts = null;
        var samples = new StringBuilder();
        var tick = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            tick++;
            var managed = await ManagedAsync(env);
            var nodesRange = await env.Gateway.RangeAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, ct);
            if (!nodesRange.IsSuccess)
            {
                lastError = nodesRange.Error?.Message;
                await Task.Delay(300, ct);
                continue;
            }

            var nodes = EtcdNodesParser.Parse(nodesRange.Value ?? []);
            var facts = await rig.Supervisor.ObserveAsync(managed, nodes, ct);
            lastFacts = facts;

            // История тиков: первые 2, затем каждый 8-й (≈12 c) — срез
            // состояния на моменты промахов предиката (mid-кейс телеметрия).
            var sampled = tick <= 2 || tick % 8 == 0;

            var tickResult = await rig.Membership.TickAsync(facts.Value, ct);
            lastTickView = TickResultView(tickResult);
            if (sampled)
                AppendTickSample(samples, tick, startedUtc, env, managed, facts, nodes, ct,
                    tickResultView: lastTickView);
            if (await done())
                return;
            await Task.Delay(300, ct);
        }

        // Хвост истории — срез на момент таймаута.
        AppendTickSample(samples, tick, startedUtc, env,
            await ManagedAsync(env), lastFacts, null, ct, final: true,
            tickResultView: lastTickView ?? "<none>");

        var diagnosis = await DiagnoseAsync(env, startedUtc);
        IReadOnlyList<ManagedDeadFact> deadFacts = lastFacts is { IsSuccess: true } f ? f.Value : [];
        var factsView = lastFacts is { IsSuccess: true }
            ? string.Join(",", deadFacts.Select(f =>
                $"{f.Member.Name ?? f.Member.NodeId}:since={(f.ProblemSinceUnix is { } s ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() - s + "s ago" : "null")},envMissing={f.EnvironmentMissing}"))
            : lastFacts?.Error?.Message ?? "<no facts>";
        var leader = await env.Gateway.StatusAsync(env.Endpoint, ct);
        var leaderView = leader.IsSuccess
            ? leader.Value?.LeaderMemberId?.ToString() ?? "none"
            : leader.Error!.Message;
        throw new TimeoutException(
            $"membership did not converge: {because}; last range error: {lastError}; last tick: {lastTickView ?? "<none>"}; deadFacts=[{factsView}]; leader={leaderView};{diagnosis}"
            + $"; ticks[{samples}]");
    }

    // Телеметрия результата тика: успех/тип+сообщение ошибки без секретов/PEM.
    private static string TickResultView(Result tick)
    {
        var view = tick.IsSuccess ? "ok" : $"err:{tick.Error!.GetType().Name}: {tick.Error.Message}";
        var pem = view.IndexOf("-----BEGIN", StringComparison.Ordinal);
        if (pem >= 0) view = view[..pem] + "<pem omitted>";
        view = view.Replace('\n', ' ').Replace('\r', ' ');
        return view.Length > 400 ? view[..400] + "..." : view;
    }

    // Сэмпл истории тиков: managed (k:имя:V/L), факты надзора, state-листы
    // нод, фаза журнала — одна строка, ~всё нужное для разбора mid-кейса.
    private static void AppendTickSample(
        StringBuilder sb, int tick, DateTimeOffset startedUtc, EtcdMembershipEnvironment env,
        IReadOnlyList<ManagedMember> managed,
        Result<IReadOnlyList<ManagedDeadFact>>? facts,
        IReadOnlyList<EtcdNodesParser.ManagedNodeState>? nodes,
        CancellationToken ct,
        bool final = false,
        string? tickResultView = null)
    {
        try
        {
            var elapsed = (int)(DateTimeOffset.UtcNow - startedUtc).TotalSeconds;
            sb.Append($"\n  t{tick:+0000;-0000}").Append(final ? "+timeout " : " ").Append($"{elapsed}s managed=[");
            foreach (var m in managed)
                sb.Append($"{m.NodeId}:{m.Name}/{(m.Member.IsLearner ? 'L' : 'V')},");
            sb.Append(']').Append(" facts=[");
            if (facts is { IsSuccess: true } fr)
                foreach (var f in fr.Value)
                    sb.Append($"{f.Member.Name ?? f.Member.NodeId}:{(f.ProblemSinceUnix is { } s ? $"since{DateTimeOffset.UtcNow.ToUnixTimeSeconds() - s}s" : "no-since")}/{(f.EnvironmentMissing ? "envMissing" : "env-ok")},");
            else
                sb.Append(facts?.Error?.Message ?? "<no-facts-call>");
            sb.Append(']');
            if (nodes is { } ns && ns.Count > 0)
            {
                sb.Append(" states=[");
                foreach (var n in ns)
                    sb.Append($"{n.NodeId}={n.State ?? "?"},");
                sb.Append(']');
            }
            if (tickResultView is not null)
                sb.Append(" tick=").Append(tickResultView);

            var work = env.Gateway.GetAsync(
                env.Endpoint, DataCluster.EtcdNode.Core.Provisioning.EtcdWorkJournal.Key, ct).ConfigureAwait(false).GetAwaiter().GetResult();
            if (work.IsSuccess && work.Value is { } w && w.Value is { Length: > 0 })
            {
                var phase = w.Value;
                var pIdx = phase.IndexOf("\"phase\"", StringComparison.Ordinal);
                if (pIdx >= 0 && phase.Length - pIdx > 90) phase = phase[..(pIdx + 90)];
                sb.Append(" journal=").Append(phase);
            }
            sb.Append('\n');
        }
        catch (Exception ex)
        {
            sb.Append("  sample-failed: ").Append(ex.Message).Append('\n');
        }
    }

    // Телеметрия таймаута (канон телеметрии): журнал фаз, member list,
    // контейнеры узлов с последними лог-строками и хронология docker-событий
    // за время кейса — «почему не сошлось».
    private static async Task<string> DiagnoseAsync(EtcdMembershipEnvironment env, DateTimeOffset sinceUtc)
    {
        var sb = new StringBuilder();
        try
        {
            var work = await env.Gateway.GetAsync(
                env.Endpoint, DataCluster.EtcdNode.Core.Provisioning.EtcdWorkJournal.Key,
                TestContext.Current.CancellationToken);
            sb.Append(" work=").Append(work.IsSuccess && work.Value is { } w ? w.Value : "<none>");
            var members = await env.Gateway.MemberListAsync(
                env.Endpoint, TestContext.Current.CancellationToken);
            if (members.IsSuccess)
                foreach (var m in members.Value)
                    sb.Append($" member[{m.Name ?? "<unstarted>"}/{(m.IsLearner ? 'L' : 'V')}:{string.Join(",", m.PeerUrls)}]");
            var ownPrefix = $"etcd-node-{env.InstallationIdHex}-";
            var ps = RunDocker($"ps -a --filter name={ownPrefix} --format \"{{{{.Names}}}}\"");
            foreach (var line in ps.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var name = line.Trim().TrimStart('/');
                if (!name.StartsWith(ownPrefix, StringComparison.Ordinal))
                    continue;
                sb.Append(" [").Append(name).Append(']');
                var logs = RunDocker($"logs --tail 3 {name}");
                foreach (var logLine in logs.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(2))
                    sb.Append(" log: ").Append(logLine.Length <= 200 ? logLine : logLine[..200]);
            }

            if (ps.Length == 0)
                sb.Append(" <docker ps empty/failed>");

            // Хронология docker-событий кейса (die/kill/create/destroy узлов):
            // events-буфер демона жив недолго — снимается ДО teardown.
            var sinceUnix = sinceUtc.ToUnixTimeSeconds();
            var events = RunDocker($"events --since {sinceUnix} --until 1s --filter type=container");
            var etcdwEvents = events.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(l => l.Contains("etcdw")).Take(40).ToList();
            if (etcdwEvents.Count > 0)
                sb.Append(" events=").Append(string.Join(" | ", etcdwEvents));
        }
        catch (Exception ex)
        {
            sb.Append(" diagnose-failed: ").Append(ex.Message);
        }

        return sb.ToString();
    }

    private static string RunDocker(string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(5000);
        return output;
    }

    // Самоочистка кейса: ЧЛЕНЫ (строго, с ретраями — контейнеры ещё на месте,
    // кворум жив; иначе remove 503-ит вечно) → контейнеры/тома → листы/
    // журнал/config → ассерт чистоты состава (канон e2e-isolation:
    // следующий кейс не должен наследовать мёртвые члены). Упорный (raft-
    // транзиент) отказ вывода → пересоздание seed-контура фикстурой: серия
    // получает чистый raft-состав, отравление не течёт в следующие кейсы.
    private static async Task CleanupAsync(Rig rig, EtcdMembershipEnvironment env)
    {
        var ct = TestContext.Current.CancellationToken;

        // 1) Члены — ДО контейнеров; ретраи: conf-change переходы дают
        // «unhealthy»/лаг member list на follower — по одному за проход.
        var removeErrors = new List<string>();
        var membersDeadline = DateTimeOffset.UtcNow.AddSeconds(60);
        while (DateTimeOffset.UtcNow < membersDeadline)
        {
            var remaining = await ManagedAsync(env);
            if (remaining.Count == 0)
                break;
            foreach (var m in remaining)
            {
                var removed = await env.Gateway.MemberRemoveAsync(env.Endpoint, m.Member.Id, ct);
                if (!removed.IsSuccess)
                    removeErrors.Add($"{m.Name}: {removed.Error?.Message}");
                await Task.Delay(500, ct);
            }
        }

        // Анти-отравление: члены не вывелись за бюджет — seed-контур
        // пересоздаётся (новый raft-состав без managed-членов).
        var stuck = await ManagedAsync(env);
        if (stuck.Count > 0)
        {
            removeErrors.Add($"seed contour reset (stuck members: {string.Join(",", stuck.Select(m => m.Name))})");
            await env.ResetSeedAsync(ct);
        }

        // 2) Контейнеры/тома узлов.
        var objects = await rig.Driver.ListNodeObjectsAsync(env.InstallationId, ct);
        if (objects.IsSuccess)
            foreach (var name in objects.Value)
            {
                if (!name.StartsWith("etcd-node-", StringComparison.Ordinal))
                    continue;
                var baseName = name.EndsWith("-data", StringComparison.Ordinal)
                    ? name[..^5]
                    : name.EndsWith("-snapshots", StringComparison.Ordinal) ? name[..^10] : name;
                if (EtcdNodeName.TryParse(baseName, out var parts)
                    && parts.InstallationId == env.InstallationId)
                    await rig.Driver.RemoveNodeAsync(parts.Name, removeVolume: true, ct);
            }

        // 3) Ключи домена (config — тоже: декларация не должна протекать).
        await rig.Claims.DisposeAsync();
        await env.Gateway.DeleteAsync(env.Endpoint, "/etcd/nodes/", prefix: true, ct);
        // Канонические факты агента и пер-узловые серты, опубликованные ригом
        // (изоляция ключей между кейсами общей фикстуры).
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ApiPrefix, prefix: true, ct);
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.InstancesPrefix, prefix: true, ct);
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.EtcdNodeServerCertsPrefix, prefix: true, ct);
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
        await env.Gateway.DeleteAsync(env.Endpoint, DataCluster.EtcdNode.Core.Provisioning.EtcdWorkJournal.Key, prefix: false, ct);

        // 4) Ассерт чистоты: managed-членов не осталось (после возможного
        // reset — состав нового seed; текст — с телеметрией remove-попыток).
        var final = await ManagedAsync(env);
        final.Should().BeEmpty(
            $"managed members must be removed by cleanup (left: {string.Join(",", final.Select(m => m.Name))}) — иначе кворум контура отравлен для следующих кейсов; remove-попытки: {string.Join(" | ", removeErrors)}");
    }

    // AAA: nodes=2 → seed + 2 managed, все started (learner → promote),
    // peer-URL managed — имена сети
    [Fact]
    public async Task ScaleUp_TwoManagedNodes_AllStarted()
    {
        var rig = NewRig();
        try
        {
            await DeclareAsync(env, 2);

            // Act: тики доводки до 3 started-членов.
            await RunUntilAsync(rig, env, async () =>
            {
                var managed = await ManagedAsync(env);
                return managed.Count == 2
                       && managed.All(m => m.Member.Name is { Length: > 0 })
                       && managed.All(m => !m.Member.IsLearner);
            }, budgetSec: 360, "2 managed started members");

            // Assert: peer-URL всех managed — имена сети (детект-паттерн).
            var managed = await ManagedAsync(env);
            managed.Should().HaveCount(2);
            managed.Select(m => m.NodeId).Should().OnlyHaveUniqueItems();
            managed.Should().OnlyContain(m => IsOwnManagedName(m.Name));
            foreach (var m in managed)
                m.Member.PeerUrls.Should().Contain(u => u == $"http://{m.Name}:2380");
            var (nodes, used) = await ReadNodesAsync(env);
            foreach (var m in managed)
            {
                nodes.Should().Contain(n => n.NodeId == m.NodeId && n.State == ManagedNodeStates.Running);
                used.Should().Contain(u => u.Name == m.Name && u.NodeId == m.NodeId && u.ModRevision == m.CreatedRevision);
            }
        }
        finally
        {
            await CleanupAsync(rig, env);
        }
    }

    // AAA: nodes=3 → nodes=2: rolling-вывод старейшего не-лидера под
    // кворум-гвардом (итог ≥ 3 с внешним seed)
    [Fact]
    public async Task ScaleDown_RollingRemoval_KeepsQuorum()
    {
        var rig = NewRig();
        try
        {
            await DeclareAsync(env, 3);
            await RunUntilAsync(rig, env, async () => (await ManagedAsync(env)).Count == 3,
                budgetSec: 200, "3 managed started members");

            // Act: снижаем декларацию — вывод одного (не лидера).
            await DeclareAsync(env, 2);
            await RunUntilAsync(rig, env, async () => (await ManagedAsync(env)).Count == 2,
                budgetSec: 60, "rolling removal to 2 managed");

            // Assert: состав 2 managed + seed, кворум жив (member list отвечает).
            var list = await env.Gateway.MemberListAsync(env.Endpoint, TestContext.Current.CancellationToken);
            list.IsSuccess.Should().BeTrue();
            list.Value.Should().HaveCount(3);
        }
        finally
        {
            await CleanupAsync(rig, env);
        }
    }

    // AAA: снос контейнера+тома ОДНОГО из двух managed (кворум выживает:
    // seed + второй узел) → авто-замена: вывод мёртвого ЧЛЕНА и доводка нового
    // по docker-факту (DockerInspectionSucceeded, ContainerNotRunning):
    // остановленный/отсутствующий контейнер заменяется немедленно, без
    // ожидания NodeDeadSec; running + health-молчание — после порога.
    [Fact]
    public async Task AutoReplace_DeadNode_NewMember()
    {
        var rig = NewRig();
        try
        {
            // Arrange: два started-узла (замена одного не роняет кворум).
            await DeclareAsync(env, 2);
            await RunUntilAsync(rig, env, async () =>
            {
                var managed = await ManagedAsync(env);
                return managed.Count == 2 && managed.All(m => m.Member.Name is { Length: > 0 });
            }, budgetSec: 480, "2 managed started members");

            // Act: снос контейнера И тома НЕ лидера. Лидер должен быть
            // СТАБИЛЕН (две пробы подряд) — иначе выборы уведут его на жертву
            // и гвард замены (не-лидер) корректно заблокирует вывод.
            ulong? leaderId = null;
            var ct2 = TestContext.Current.CancellationToken;
            for (var i = 0; i < 20; i++)
            {
                var s1 = (await env.Gateway.StatusAsync(env.Endpoint, ct2)).Value?.LeaderMemberId;
                await Task.Delay(300, ct2);
                var s2 = (await env.Gateway.StatusAsync(env.Endpoint, ct2)).Value?.LeaderMemberId;
                if (s1 is not null && s1 == s2)
                {
                    leaderId = s1;
                    break;
                }
            }

            leaderId.Should().NotBeNull("stable leader expected before killing a non-leader");
            // Жертва — ДЕТЕРМИНИРОВАННА: старейший не-лидер (паттерн
            // PickRemoveCandidate). Порядок member list недетерминирован
            // (шаг 1 ruling) — First по списку ловил то k1, то k2.
            var dead = (await ManagedAsync(env))
                .Where(m => m.Member.Id != leaderId)
                .OrderBy(m => m.CreatedRevision)
                .First();
            var killed = await rig.Driver.RemoveNodeAsync(dead.Name, removeVolume: true, TestContext.Current.CancellationToken);
            killed.IsSuccess.Should().BeTrue(killed.Error?.Message);
            // Проблема наблюдается дольше порога (NodeDeadSec=6): надзор
            // фиксирует первое наблюдение с первого тика RunUntilAsync ниже —
            // ждём замену в цикле без фиксированного сна.
            await RunUntilAsync(rig, env, async () =>
            {
                var managed = await ManagedAsync(env);
                if (managed.Count != 2
                    || !managed.All(m => m.Member.Name is { Length: > 0 })
                    || !managed.All(m => !m.Member.IsLearner)
                    || !managed.All(m => m.Member.Id != dead.Member.Id))
                    return false;
                // CleanupOrphanKeysAsync (A6) исполняется следующим тиком после
                // успешного нового члена — ждём его в том же бюджете сходимости.
                var (nodes, used) = await ReadNodesAsync(env);
                return !nodes.Any(n => n.NodeId == dead.NodeId)
                       && !used.Any(u => u.Name == dead.Name);
            }, budgetSec: 480, "dead member replaced by a new started member");

            // Assert: состав 2 managed, мёртвого ЧЛЕНА нет; полная замена
            // (Q1-a) даёт НОВЫЙ member-ID и новое случайное имя (<n>):
            // tombstone REMOVING по <n> и /etcd/nodes/used/<name> не дают
            // переиспользовать старое имя до успешного нового члена; после
            // успеха ключи выведенного узла удаляются (решение №5).
            var managed2 = await ManagedAsync(env);
            managed2.Should().HaveCount(2);
            managed2.Select(m => m.Member.Id).Should().NotContain(dead.Member.Id);
            managed2.Select(m => m.Name).Should().NotContain(dead.Name);
            managed2.Select(m => m.NodeId).Should().NotContain(dead.NodeId);
            managed2.Should().OnlyContain(m => IsOwnManagedName(m.Name));
            managed2.Max(m => m.CreatedRevision).Should().BeGreaterThan(dead.CreatedRevision);
            managed2.Should().OnlyContain(m => !m.Member.IsLearner);
            await AssertNodeKeysRemovedAsync(env, dead.NodeId, dead.Name);
        }
        finally
        {
            await CleanupAsync(rig, env);
        }
    }

    // AAA: orphan — контейнер узла без члена в составе сносится надзором
    // (от 2 managed: вывод одного члена member-API не роняет кворум 3 voting)
    [Fact]
    public async Task Orphan_ContainerWithoutMember_Removed()
    {
        // Прямой движок для подготовки контрастного состояния (snapshots-only
        // сирота + own-only неатрибутированный том) и финальной зачистки.
        await using var directFactory = new DataCluster.Shared.Docker.DockerEngineFactory();
        await using var directEngine = directFactory.Create("unix:///var/run/docker.sock", "local");
        var rig = NewRig();
        var foreignName = EtcdNodeName.Format(env.InstallationId, ulong.MaxValue);
        try
        {
            await DeclareAsync(env, 2);
            await RunUntilAsync(rig, env, async () => (await ManagedAsync(env)).Count == 2,
                budgetSec: 480, "2 managed started members");

            // Act: вывод члена member-API (контейнер остаётся — orphan).
            var victim = (await ManagedAsync(env))
                .OrderByDescending(m => m.CreatedRevision).First();
            var survivor = (await ManagedAsync(env)).First(m => m.Name != victim.Name);
            // «unhealthy cluster» на member-remove — транзиент raft-лага:
            // ретраи до успеха: до 60 попыток с паузой 500 мс — бюджет 30 с.
            Result removed = Result.Failed(new ApplicationException("not attempted"));
            for (var i = 0; i < 60; i++)
            {
                removed = await env.Gateway.MemberRemoveAsync(
                    env.Endpoint, victim.Member.Id, TestContext.Current.CancellationToken);
                if (removed.IsSuccess)
                    break;
                await Task.Delay(500, TestContext.Current.CancellationToken);
            }

            removed.IsSuccess.Should().BeTrue(removed.Error?.Message);
            // Убираем контейнер и data-том до orphan-cleanup: остаётся только
            // snapshots-сирота (контейнера нет) + чужой неатрибутированный том.
            var containerRemoved = await rig.Driver.RemoveNodeAsync(
                victim.Name, removeVolume: false, TestContext.Current.CancellationToken);
            containerRemoved.IsSuccess.Should().BeTrue(containerRemoved.Error?.Message);
            var dataDeleted = await directEngine.DeleteVolumeAsync(
                $"{victim.Name}-data", TestContext.Current.CancellationToken);
            dataDeleted.IsSuccess.Should().BeTrue(dataDeleted.Error?.Message);
            var foreignVolume = await directEngine.EnsureVolumeAsync(
                $"{foreignName}-data", TestContext.Current.CancellationToken);
            foreignVolume.IsSuccess.Should().BeTrue(foreignVolume.Error?.Message);
            var cleanup = await rig.Supervisor.OrphanCleanupAsync(
                TestContext.Current.CancellationToken);

            // Assert: объекты выведенного члена снесены; выживший член жив
            // (orphan-cleanup сверяется с ФАКТИЧЕСКИМ составом на момент
            // решения, а не со снимком вызывающего тика).
            cleanup.IsSuccess.Should().BeTrue(cleanup.Error?.Message);
            var objects = await rig.Driver.ListNodeObjectsAsync(env.InstallationId, TestContext.Current.CancellationToken);
            var nodeObjects = objects.Value
                .Where(o => o.StartsWith("etcd-node-", StringComparison.Ordinal)).ToList();
            nodeObjects.Should().NotContain(o => o.StartsWith(victim.Name, StringComparison.Ordinal),
                "orphan objects of the removed member are removed even if /etcd/nodes/used/ still holds its name");
            nodeObjects.Should().Contain(survivor.Name,
                "the container of the live member is kept by the fact-based orphan cleanup");
            nodeObjects.Should().Contain($"{foreignName}-data",
                "unattributed foreign volume is never deleted by orphan cleanup");
        }
        finally
        {
            await CleanupAsync(rig, env);
            // own-only зачистка неатрибутированного тома (драйвер его не трогает).
            await directEngine.DeleteVolumeAsync($"{foreignName}-data", TestContext.Current.CancellationToken);
            (await directEngine.VolumeExistsAsync($"{foreignName}-data", TestContext.Current.CancellationToken))
                .Value.Should().BeFalse("own-only foreign volume is removed after the test");
        }
    }

    // N27: объекты чужого installationId (даже с label etcdnode=member и
    // -data/-snapshots) не попадают в перечисление своего installationId и
    // не сносятся orphan-cleanup; чужой контур хоста не трогается.
    [Fact]
    public async Task OrphanCleanup_ForeignInstallationIdObjects_AreNotListedOrRemoved()
    {
        var ct = TestContext.Current.CancellationToken;
        var foreignId = env.InstallationId == 0x1234 ? (ushort)0x5678 : (ushort)0x1234;
        var foreignName = EtcdNodeName.Format(foreignId,
            ulong.Parse(env.RunTag + "00000000", System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture));
        var foreignNetwork = $"foreign-{env.RunTag}";
        var dataVolume = $"{foreignName}-data";
        var snapshotsVolume = $"{foreignName}-snapshots";
        var createdNetwork = false;
        var createdContainer = false;
        var createdVolumes = new List<string>();
        try
        {
            RunDocker($"network create {foreignNetwork}");
            createdNetwork = true;
            foreach (var volume in new[] { dataVolume, snapshotsVolume })
            {
                RunDocker($"volume create --label etcdnode=member {volume}").Trim()
                    .Should().Be(volume);
                createdVolumes.Add(volume);
            }
            RunDocker(
                $"create --name {foreignName} --label etcdnode=member --network {foreignNetwork} --volume {dataVolume}:/data {BranchImageTag.Image("datacluster/etcdnode")}");
            createdContainer = true;

            var rig = NewRig();
            var objects = await rig.Driver.ListNodeObjectsAsync(env.InstallationId, ct);
            objects.IsSuccess.Should().BeTrue(objects.Error?.Message);
            objects.Value.Should().NotContain(foreignName);
            objects.Value.Should().NotContain(dataVolume);
            objects.Value.Should().NotContain(snapshotsVolume);

            var cleanup = await rig.Supervisor.OrphanCleanupAsync(ct);
            cleanup.IsSuccess.Should().BeTrue(cleanup.Error?.Message);
            RunDocker($"ps -a --filter name=^/{foreignName}$ --format \"{{{{.Names}}}}\"").Trim()
                .Should().Be(foreignName, "container of another installationId must survive orphan-cleanup");
            foreach (var volume in createdVolumes)
                RunDocker($"volume inspect {volume} --format \"{{{{.Name}}}}\"").Trim()
                    .Should().Be(volume, "volume of another installationId must survive orphan-cleanup");
        }
        finally
        {
            if (createdContainer)
            {
                var labels = RunDocker(
                    $"inspect --format \"{{{{.Config.Labels.etcdnode}}}}\" {foreignName}");
                if (labels.Trim() == "member")
                    RunDocker($"rm -f {foreignName}");
            }
            foreach (var volume in createdVolumes)
            {
                var labels = RunDocker(
                    $"volume inspect {volume} --format \"{{{{.Labels.etcdnode}}}}\"");
                if (labels.Trim() == "member")
                    RunDocker($"volume rm {volume}");
            }
            if (createdNetwork)
                RunDocker($"network rm {foreignNetwork}");
        }
    }

    // AAA: краш-окно promote→RUNNING (член уже voting, state-лист не дописан:
    // процесс умер между MemberPromote и put) — resume-ветка сверяет факт по
    // свежему составу (promote voting-члена etcd 3.5 отвергает перманентно),
    // дописывает state=RUNNING; узел не застревает в PROVISIONING навсегда
    [Fact]
    public async Task Resume_PromotedMemberWithoutRunningState_Converges()
    {
        var rig = NewRig();
        try
        {
            // Arrange: один started managed-узел (state=RUNNING пройден тиком).
            await DeclareAsync(env, 1);
            await RunUntilAsync(rig, env, async () =>
            {
                var managed = await ManagedAsync(env);
                return managed.Count == 1
                       && managed.All(m => m.Member.Name is { Length: > 0 })
                       && managed.All(m => !m.Member.IsLearner);
            }, budgetSec: 360, "1 managed started voting member");

            // Симуляция краш-окна: state-лист откат в PROVISIONING (член
            // реально voting — put между promote и state не состоялся).
            var member = (await ManagedAsync(env)).Single();
            await env.Gateway.PutAsync(env.Endpoint, EtcdDomainKeys.StateKey(member.NodeId),
                $"\"{ManagedNodeStates.Provisioning}\"", lease: null, TestContext.Current.CancellationToken);

            // Act: тики доводки — already-voting ветка дописывает RUNNING.
            await RunUntilAsync(rig, env, async () =>
            {
                var range = await env.Gateway.RangeAsync(
                    env.Endpoint, EtcdDomainKeys.StateKey(member.NodeId), TestContext.Current.CancellationToken);
                return range.IsSuccess && range.Value is [{ Value: var v }] && v.Trim('"') == ManagedNodeStates.Running;
            }, budgetSec: 60, "state leaf converges back to RUNNING for an already-voting member");

            // Assert: член по-прежнему voting, состав не изменился (никаких
            // лишних member-add/remove в окне resume).
            var after = await ManagedAsync(env);
            after.Should().HaveCount(1);
            after.Single().Member.Id.Should().Be(member.Member.Id);
            after.Single().Member.IsLearner.Should().BeFalse("the member was never demoted back to learner");
        }
        finally
        {
            await CleanupAsync(rig, env);
        }
    }

    // N14: автомат seed на ЖИВОМ etcd (не fake): условие N=1 voting RUNNING →
    // move-leader etcd (seed — лидер etcd) → member remove себя → fake self-stop.
    [Fact]
    public async Task SeedLifecycle_RealEtcd_MovesLeaderRemovesSelf_ThenSelfStop()
    {
        var rig = NewRig();
        string? managedName = null;
        try
        {
            var ct = TestContext.Current.CancellationToken;
            await DeclareAsync(env, 1);
            await RunUntilAsync(rig, env, async () =>
            {
                var managed = await ManagedAsync(env);
                return managed.Count == 1 && managed.All(m => !m.Member.IsLearner && m.Member.Name is { Length: > 0 });
            }, budgetSec: 30, "1 managed voting started member for seed lifecycle");
            managedName = (await ManagedAsync(env)).Single().Name;

            // Декоратор гейтвея — ОДИН И ТОТ ЖЕ для supervisor/provisioner и
            // SeedLifecycleProcess: probe-URL http://etcd-node-<i>-<n>:2379 (включая
            // пробу кандидата в PickHealthyManaged) — пер-узловой фейк по факту
            // узла; member-API и http://localhost:2379 — рерайтер на endpoint
            // риг-среды (хост-процесс теста не резолвит имена сети контура).
            var gateway = new RigGateway(env.Gateway, env.Endpoint, rig.Driver);
            var stop = new RecordingSelfStop();
            var seed = new SeedLifecycleProcess(
                gateway, stop, "etcd-seed", installationId: env.InstallationId);

            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (seed.State != SeedLifecycleState.Stopped && DateTimeOffset.UtcNow < deadline)
            {
                await seed.TickAsync(ct);
                await Task.Delay(500, ct);
            }

            seed.State.Should().Be(SeedLifecycleState.Stopped, $"seed state {seed.State}; ticks run against real etcd");
            stop.Calls.Should().ContainSingle().Which.Should().Be("etcd-seed", "self-stop goes through IContainerSelfStop");
            // После member remove endpoint seed (env.Endpoint) больше не
            // обслуживает кластер, а probe-URL узла через рерайтер уводился бы
            // на мёртвый seed — состав читаем ИЗНУТРИ сети (docker exec etcdctl;
            // auth риг-etcd включён харнессом — учётные данные root, пароль
            // фикстуры; значение не логируется).
            var members = RunDocker(
                $"exec {managedName} etcdctl --user=root:{EtcdMembershipEnvironment.TestPassword} member list");
            members.Should().NotContain("etcd-seed",
                "seed removed itself from the real etcd member list");
            members.Should().Contain($"http://{managedName}:2380",
                "the managed voting node stays in the real etcd cluster after seed removal");
        }
        finally
        {
            if (managedName is not null)
                await rig.Driver.RemoveNodeAsync(managedName, removeVolume: true, TestContext.Current.CancellationToken);
            await rig.Claims.DisposeAsync();
            await env.ResetSeedAsync(TestContext.Current.CancellationToken); // bare etcd-seed fixture после member remove
        }
    }

    // Отложенный тест задачи 8 (гейт MembershipProcess.AddAsync: отказ
    // доставки пароля → RemoveAsync-откат члена — контейнер без auth в контур
    // не вводим): риг с отказывающим двойком; доставка зафиксирована на k=1,
    // член откатан (состава нет), контейнер узла снят.
    [Fact]
    public async Task AddAsync_PasswordDeliveryFailed_RollsBackMember()
    {
        var rig = NewRig(passwordDeliveryFails: true);
        try
        {
            await DeclareAsync(env, 1);

            // Act: тик — AddAsync: member-add → контейнер → гейт отказывает →
            // RemoveAsync-откат (one-shot за тик; предикат выполняется по итогу
            // первого тика — следующий не нужен).
            await RunUntilAsync(rig, env, async () =>
                rig.Delivery.Delivered.Count > 0 && (await ManagedAsync(env)).Count == 0,
                budgetSec: 180, "password delivery failure rolls the member back");

            // Assert: доставка попыткилась (k=1); откат выполнен — managed-
            // членов нет, контейнер узла снят (removeVolume:true у гейта —
            // атрибутированные тома удалены драйвером; tombstone REMOVING по <n>
            // и запись /etcd/nodes/used/<name> остаются до успешного нового члена,
            // CleanupAsync убирает ключи).
            rig.Delivery.Delivered.Should().ContainSingle("the gate called delivery once for the generated member name");
            var deliveredName = rig.Delivery.Delivered[0];
            EtcdNodeName.TryParse(deliveredName, out var parsed).Should().BeTrue();
            parsed.InstallationId.Should().Be(env.InstallationId);
            (await ManagedAsync(env)).Should().BeEmpty(
                "the member is rolled back by RemoveAsync after a failed password delivery");
            var objects = await rig.Driver.ListNodeObjectsAsync(env.InstallationId, TestContext.Current.CancellationToken);
            objects.IsSuccess.Should().BeTrue(objects.Error?.Message);
            objects.Value.Should().NotContain(deliveredName,
                "the container of the rolled-back member is removed by the gate");
            var (nodes, used) = await ReadNodesAsync(env);
            nodes.Should().Contain(n => n.NodeId == parsed.NodeId.ToString("x16", System.Globalization.CultureInfo.InvariantCulture)
                && n.State == ManagedNodeStates.Removing,
                "tombstone REMOVING protects the generated name until a new member succeeds");
            used.Should().Contain(u => u.Name == deliveredName
                && u.NodeId == parsed.NodeId.ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
                "used registry holds the current name with its <n> value");
        }
        finally
        {
            await CleanupAsync(rig, env);
        }
    }

    private sealed class RecordingSelfStop : IContainerSelfStop
    {
        public List<string> Calls { get; } = [];

        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
        {
            Calls.Add(nodeName);
            return Task.FromResult(Result.Success());
        }
    }

    // Декоратор гейтвея рига: probe-URL http://etcd-node-<i>-<n>:2379 — пер-узловой
    // фейк по ФАКТУ узла (InspectNodeAsync: живой контейнер → Success,
    // мёртвый/отсутствующий → Failed) — рерайт probe-URL на seed ЗАПРЕЩЁН
    // (пробы всегда успешны, смерть узла не видна); http://localhost:2379 и
    // прочие endpoint'ы — рерайтер на endpoint риг-среды.
    private sealed class RigGateway(IEtcdGateway inner, string targetEndpoint, PlainEtcdNodeDriver driver)
        : IEtcdGateway
    {
        private static readonly string ProbePrefix = "http://etcd-node-";
        private static readonly string ProbeSuffix = ":2379";

        private static bool IsProbe(string endpoint)
            => endpoint.StartsWith(ProbePrefix, StringComparison.Ordinal)
               && endpoint.EndsWith(ProbeSuffix, StringComparison.Ordinal);

        private async Task<Result<EtcdStatusPayload>> ProbeAsync(string endpoint, CancellationToken ct)
        {
            // Откусываем только схему http:// и порт :2379: EtcdNodeName.TryParse
            // ждёт полное имя etcd-node-<i>-<n>, а не только <i>-<n>.
            var name = endpoint["http://".Length..^ProbeSuffix.Length];
            if (!EtcdNodeName.TryParse(name, out var parts))
                return Result<EtcdStatusPayload>.Failed(
                    new ApplicationException($"bad probe endpoint: {endpoint}"));
            var inspect = await driver.InspectNodeAsync(parts.Name, ct);
            if (!inspect.IsSuccess)
                return Result<EtcdStatusPayload>.Failed(inspect.Error!);
            return inspect.Value is { Running: true }
                ? Result<EtcdStatusPayload>.Success(new EtcdStatusPayload("rig-probe", null, null, null, null, null))
                : Result<EtcdStatusPayload>.Failed(new ApplicationException($"{parts.Name} is not running"));
        }

        // Мутирующие member-RPC идут на клиентский URL лидера etcd из member
        // list (05-membership.md §6): http://etcd-seed:2379 или
        // http://etcd-node-<i>-<n>:2379 — в хост-процессе рига они не резолвятся,
        // поэтому, как и localhost, рерайтятся на endpoint риг-среды. Пробы
        // StatusAsync (IsProbe) обрабатываются до Rewrite.
        private string Rewrite(string endpoint)
            => endpoint == "http://localhost:2379"
               || endpoint == "http://etcd-seed:2379"
               || IsProbe(endpoint)
                ? targetEndpoint
                : endpoint;

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => inner.RangeAsync(Rewrite(endpoint), prefix, ct);

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => inner.GetAsync(Rewrite(endpoint), key, ct);

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
            => inner.PutAsync(Rewrite(endpoint), key, value, lease, ct);

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
            => inner.DeleteAsync(Rewrite(endpoint), keyOrPrefix, prefix, ct);

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
            => inner.TxnAsync(Rewrite(endpoint), req, ct);

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => inner.LeaseGrantAsync(Rewrite(endpoint), ttlSec, ct);

        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseRevokeAsync(Rewrite(endpoint), lease, ct);

        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => inner.LeaseKeepaliveAsync(Rewrite(endpoint), lease, ct);

        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => inner.SnapshotSaveAsync(Rewrite(endpoint), ct);

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
            => IsProbe(endpoint) ? ProbeAsync(endpoint, ct) : inner.StatusAsync(Rewrite(endpoint), ct);

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => inner.MemberListAsync(Rewrite(endpoint), ct);

        public async Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        {
            var added = await inner.MemberAddAsync(Rewrite(endpoint), peerUrls, isLearner, name, ct);
            // A5 (l-etcdnode-server-cert.md §3): серт узла выпускается ДО создания
            // контейнера, подпись — общим CA рига из /workers/api_tls/etcdnode.
            if (added.IsSuccess && added.Value.Name is { Length: > 0 } addedName)
                await EnsureNodeServerCertAsync(addedName, ct);
            return added;
        }

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
            => inner.MemberRemoveAsync(Rewrite(endpoint), memberId, ct);

        public async Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        {
            var promoted = await inner.MemberPromoteAsync(Rewrite(endpoint), memberId, ct);
            // Имитация канонических фактов агента ПОСЛЕ promote (Program.cs:134–145,
            // 522–550, ClaimStore.cs:424–435, a-membership.md:144–146): реальный
            // пароль managed-агенту в риге не доставляется
            // (RecordingPasswordDelivery), поэтому риг публикует /etcd/instances/<name>
            // и /etcd/api/<name> с cert_thumbprint == отпечатку ключа серта узла;
            // лидер сам переводит state в RUNNING по проверке этих фактов.
            if (promoted.IsSuccess)
            {
                var members = await inner.MemberListAsync(targetEndpoint, ct);
                var name = members.IsSuccess
                    ? members.Value.FirstOrDefault(m => m.Id == memberId)?.Name
                    : null;
                if (name is { Length: > 0 })
                    await PublishAgentCanonicalFactsAsync(name, ct);
            }
            return promoted;
        }

        private async Task<string?> EnsureNodeServerCertAsync(string name, CancellationToken ct)
        {
            var certKey = EtcdDomainKeys.NodeServerCertKey(name);
            var read = await inner.GetAsync(targetEndpoint, certKey, ct);
            if (!read.IsSuccess)
                return null;
            var existing = read.Value is { } kv ? ApiTlsJson.ParseWorkerServer(kv.Value) : null;
            if (existing is not null)
            {
                try
                {
                    return ApiTlsValidator.Thumbprint(existing.CertPem);
                }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    // Битый PEM — перевыпуск, как в ApiTlsProcess.IssueNodeServerCertAsync.
                }
            }

            var caRead = await inner.GetAsync(targetEndpoint, EtcdDomainKeys.CertKey, ct);
            if (!caRead.IsSuccess || caRead.Value is null)
                return null;
            var ca = ApiTlsJson.ParseServer(caRead.Value.Value);
            if (ca?.ClientCaPem is null || ca.ClientCaKeyPem is null)
                return null;
            var now = DateTimeOffset.UtcNow;
            var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
                new ApiTlsCaMaterial(ca.ClientCaPem, ca.ClientCaKeyPem),
                name,
                [name, "localhost", "host.docker.internal"],
                [System.Net.IPAddress.Parse("127.0.0.1")],
                now);
            var put = await inner.PutAsync(targetEndpoint, certKey,
                ApiTlsJson.SerializeClient(new ApiTlsClientMaterial(
                    certPem, keyPem, now.ToUnixTimeSeconds(), "etcdnode")), null, ct);
            return put.IsSuccess ? ApiTlsValidator.Thumbprint(certPem) : null;
        }

        private async Task PublishAgentCanonicalFactsAsync(string name, CancellationToken ct)
        {
            var thumb = await EnsureNodeServerCertAsync(name, ct);
            if (thumb is null)
                return;
            var instances = await inner.PutAsync(
                targetEndpoint, EtcdDomainKeys.InstancesPrefix + name, name, null, ct);
            if (!instances.IsSuccess)
                return;
            var apiJson = $$"""{"url":"https://{{name}}:8080","instance":"{{name}}","since_unix":{{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}},"cert_thumbprint":"{{thumb}}"}""";
            await inner.PutAsync(
                targetEndpoint, EtcdDomainKeys.ApiPrefix + name, apiJson, null, ct);
        }

        public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
            => inner.MoveLeaderAsync(Rewrite(endpoint), targetMemberId, ct);

        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => inner.AlarmAsync(Rewrite(endpoint), ct);

        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => inner.CompactAsync(Rewrite(endpoint), revision, ct);

        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => inner.DefragmentAsync(Rewrite(endpoint), ct);
    }

    // Посев ветки /settings/** и серта API (arch/etcdnode/00-etcd-contract.md §5):
    // managed-узлы стартуют с минимальным env и читают конфигурацию из etcd —
    // поэтому rig сеет настройки (значения прежнего env-шаблона) до доводки.
    private static async Task SeedSettingsAsync(
        EtcdMembershipEnvironment env, EtcdProvisioningOptions options,
        string apiCert, string apiKey, string clientCaPem, string clientCaKeyPem)
    {
        var ct = TestContext.Current.CancellationToken;
        var put = (string key, string value) => env.Gateway.PutAsync(env.Endpoint, key, value, null, ct);
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.InstallationId, env.InstallationIdHex);
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.Mode, "docker");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostName(0), "local");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerHostEndpoint(0), "unix:///var/run/docker.sock");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerNetwork, env.NetworkName);
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.DockerImage, BranchImageTag.Image("datacluster/etcdnode"));
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeBootSec, options.NodeBootSec.ToString());
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsNodeDeadSec, options.NodeDeadSec.ToString());
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.ThresholdsHealthIntervalSec, options.HealthIntervalSec.ToString());
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsScanIntervalSec, "5");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsKeepaliveSec, "5");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogEnabled, "true");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogMultiplier, "2");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.LoopsWatchdogCheckIntervalSec, "15");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsIntervalMin, "360");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsMinIntervalSec, "5");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetryIntervalSec, "300");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsTimeoutSec, "30");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionFiles, "3");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsRetentionObjects, "3");
        await put(DataCluster.EtcdNode.Core.Etcd.SettingsKeys.SnapshotsMaintenanceIntervalMin, "60");
        await env.Gateway.PutAsync(env.Endpoint, EtcdDomainKeys.CertKey,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                cert_pem = apiCert,
                key_pem = apiKey,
                client_ca_pem = clientCaPem,
                client_ca_key_pem = clientCaKeyPem,
                updated_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                updated_by = "it-rig",
            }), null, ct);
    }
}
