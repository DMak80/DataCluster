using System.Net;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

[Collection(EtcdNodeLiveLeaderCollection.Name)]
public sealed class SingleLeaderTests(EtcdNodeLiveLeaderEnvironment env)
{
    [Fact]
    public async Task OneLeaderAgent_RunsMembershipAndSnapshots_NoSecondLeaderClaim()
    {
        var ct = TestContext.Current.CancellationToken;
        var managedNames = new List<string>();
        try
        {
            // S3-цель есть — слепок лидера выгружается (state=OK).
            await env.SeedEtcdBackupClusterAsync();
            // Декларация N=2: живой лидер-агент (владелец /etcd/leader) сам
            // создаёт два managed-контейнера etcd-node-<i>-<n> с полной конфигурацией
            // и порт-диапазоном из динамического окна (N11).
            var put = await env.PutAsync(EtcdDomainKeys.ConfigKey,
                EtcdConfigJson.Serialize(2, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            put.IsSuccess.Should().BeTrue(put.Error?.Message);

            // N13: ожидание provisioning — не более 3 шагов по 30 с (90 с итого);
            // каждый шаг — самостоятельный поллинг ≤ 30 с с диагностикой при провале.
            var converged = false;
            for (var step = 0; step < 3 && !converged; step++)
            {
                var stepDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
                while (DateTimeOffset.UtcNow < stepDeadline)
                {
                    var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                    if (members.IsSuccess)
                    {
                        var used = await UsedNamesAsync(env, ct);
                        var (managed, _) = EtcdContourMembers.Build(members.Value, used, env.InstallationId);
                        managedNames = managed.Select(m => m.NodeId).Distinct().ToList();
                        if (managed.Count >= 2 && managed.All(m => !m.Member.IsLearner))
                        {
                            var statesOk = true;
                            foreach (var nodeId in managedNames)
                            {
                                var st = await env.GetAsync(EtcdDomainKeys.StateKey(nodeId));
                                if (st.Value?.Value.Trim('"') != ManagedNodeStates.Running) statesOk = false;
                            }
                            if (statesOk) { converged = true; break; }
                        }
                    }
                    await Task.Delay(1000, ct);
                }
            }
            converged.Should().BeTrue(
                $"live leader agent did not converge membership to N=2 within 3 steps of 30 s (managed node ids: {string.Join(",", managedNames)})");

            var finalMembers = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            var (finalUsed, finalNodes) = await ReadNodesAsync(env, ct);
            var (finalManaged, _) = EtcdContourMembers.Build(finalMembers.Value, finalUsed, env.InstallationId);
            finalManaged.Should().HaveCountGreaterThanOrEqualTo(2, "the live leader agent reconciled membership to N=2");
            finalManaged.Should().OnlyContain(m => !m.Member.IsLearner);
            finalManaged.Should().OnlyContain(m => IsOwnManagedName(m.Name));
            finalManaged.Select(m => m.NodeId).Should().OnlyHaveUniqueItems();
            foreach (var m in finalManaged)
            {
                finalNodes.Should().Contain(n => n.NodeId == m.NodeId
                    && n.State == ManagedNodeStates.Running && n.PlacedOn != null && n.PlacedOn.Length > 0);
                finalUsed.Should().Contain(u => u.Name == m.Name && u.NodeId == m.NodeId
                    && u.ModRevision == m.CreatedRevision);
            }
            managedNames = finalManaged.Select(m => m.Name).ToList();
            // N24/N8: managed-узлы НЕ публикуют портов на хост (только
            // внутренняя docker-сеть): PortBindings и NetworkSettings.Ports пусты.
            foreach (var name in managedNames)
            {
                var bindings = await env.DockerCliAsync(
                    $"inspect --format \"{{{{len .HostConfig.PortBindings}}}}\" {name}");
                bindings.Trim().Should().Be("0",
                    $"{name} must not publish any host ports (HostConfig.PortBindings)");
                var portsJson = await env.DockerCliAsync(
                    $"inspect --format \"{{{{json .NetworkSettings.Ports}}}}\" {name}");
                portsJson.Trim().Should().NotContain("HostPort",
                    $"{name} must have no published host ports (NetworkSettings.Ports): {portsJson.Trim()}");
                var restartPolicy = (await env.DockerCliAsync(
                    $"inspect --format \"{{{{.HostConfig.RestartPolicy.Name}}}}\" {name}")).Trim();
                restartPolicy.Should().BeOneOf(new[] { "", "no" },
                    $"managed {name} must have no docker restart policy (06-node-supervision.md §5)");
            }

            // Один клейм /etcd/leader; его держатель — агент одного из узлов
            // контура (внешний или managed); статус слепков пишет тот же лидер
            // (один процесс на узел).
            var leaderKv = (await env.GetAsync(EtcdDomainKeys.LeaderKey)).Value;
            leaderKv.Should().NotBeNull();
            leaderKv!.Value.Should().Contain("\"instance\":\"");
            var claimHolders = new[] { env.NodeName(1), env.NodeName(2), env.NodeName(3) }
                .Concat(managedNames).ToArray();
            claimHolders.Should().Contain(n =>
                    leaderKv.Value.Contains($"\"instance\":\"{n}\"", StringComparison.Ordinal),
                "the single /etcd/leader claim holder must be an agent of this contour");
            var statusDeadline = DateTimeOffset.UtcNow.AddSeconds(30); // N13: ≤ 30 с на ожидание
            EtcdSnapshotStatus? status = null;
            while (DateTimeOffset.UtcNow < statusDeadline)
            {
                var kv = await env.GetAsync(EtcdSnapshotStatusJson.Key);
                if (kv.Value is { } found && EtcdSnapshotStatusJson.Parse(found.Value) is { State: "OK" } ok)
                { status = ok; break; }
                await Task.Delay(1000, ct);
            }
            status.Should().NotBeNull("the same leader agent exported snapshots to S3 and wrote /etcd/snapshots=OK within 30 s");
            var secondClaim = await env.GetAsync("/etcdworker/leader");
            secondClaim.Value.Should().BeNull("no second leader claim exists");
        }
        finally
        {
            // N20: сначала снимаем декларацию /etcd/config (иначе живой лидер
            // по MembershipProcess.cs:102–103 снова добавляет managed-члена на
            // место удалённого), сохраняя /etcd/nodes/used/: при удалённом
            // /etcd/nodes/ EtcdContourMembers.Build не видит managed и цикл
            // MemberRemoveAsync не выводит их из raft, оставляя мёртвых
            // voting-членов с удалёнными контейнерами. После пустого
            // managed-набора снимаем /etcd/nodes/ и own-only сносим свои
            // контейнеры/тома, проверяя их отсутствие.
            await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
            var cleanupDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < cleanupDeadline)
            {
                var list = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                if (!list.IsSuccess) { await Task.Delay(500, ct); continue; }
                var used = await UsedNamesAsync(env, ct);
                var (managed, _) = EtcdContourMembers.Build(list.Value, used, env.InstallationId);
                if (managed.Count == 0) break;
                foreach (var m in managed)
                    await env.Gateway.MemberRemoveAsync(env.Endpoint, m.Member.Id, ct);
                await Task.Delay(500, ct);
            }
            var afterRemoval = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            afterRemoval.IsSuccess.Should().BeTrue(afterRemoval.Error?.Message);
            var (leftUsed, _) = await ReadNodesAsync(env, ct);
            var (leftManaged, _) = EtcdContourMembers.Build(afterRemoval.Value, leftUsed, env.InstallationId);
            leftManaged.Should().BeEmpty("managed members must be removed from raft before container cleanup (N20)");
            await env.Gateway.DeleteAsync(env.Endpoint, "/etcd/nodes/", prefix: true, ct);
            await env.CleanupOwnManagedObjectsAsync(ct);
            await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.WorkKey, prefix: false, ct);
            var finalMembers = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            finalMembers.IsSuccess.Should().BeTrue(finalMembers.Error?.Message);
            finalMembers.Value.SelectMany(m => m.PeerUrls)
                .Where(url => EtcdNodeName.TryParsePeerUrl(url, out var parts)
                              && parts.InstallationId == env.InstallationId)
                .Should().BeEmpty("own managed peer URLs must not remain in raft after teardown (N20)");
        }
    }

    // POST /api/etcd/stop (h-node-stop.md): внешний узел (external) —
    // docker-stop своего контейнера агента; политика перезапуска у
    // external-контейнера не ставится — останов терминальный, авто-подъёма
    // нет. В finally возвращаем узел в контур для остальных тестов коллекции.
    [Fact]
    public async Task StopApi_ExternalNode_Returns202_StopsContainer_NoAutoRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var node = env.NodeName(3);
        var beforeId = (await env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {node}")).Trim();
        try
        {
            using var client = env.CreateEtcdNodeApiClient(node);
            using var response = await client.PostAsync("/api/etcd/stop", content: null, ct);

            response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            // Агент переводит процесс останова в STOP_REQUESTED и отдаёт 202;
            // docker-stop выполняет тик процесса (ScanIntervalSec) — контейнер
            // останавливается и с той же политикой не поднимается сам.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            var running = "";
            while (DateTimeOffset.UtcNow < deadline)
            {
                running = (await env.DockerCliAsync($"inspect --format \"{{{{.State.Running}}}}\" {node}")).Trim();
                if (running == "false") break;
                await Task.Delay(500, ct);
            }
            running.Should().Be("false", "POST /api/etcd/stop must docker-stop the container of the external node");

            var policy = (await env.DockerCliAsync($"inspect --format \"{{{{.HostConfig.RestartPolicy.Name}}}}\" {node}")).Trim();
            policy.Should().BeOneOf("", "no", "external container has no restart policy — no auto-restart after stop");
            var sameId = (await env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {node}")).Trim();
            sameId.Should().Be(beforeId, "docker stop does not recreate the container");
        }
        finally
        {
            var stopped = CancellationToken.None;
            var running = (await env.DockerCliAsync($"inspect --format \"{{{{.State.Running}}}}\" {node}")).Trim();
            if (running != "true")
                await env.DockerCliAsync($"start {node}");
            // Docker Desktop после останова/старта может выделить новые host-порты —
            // клиент и endpoint'ы пересобираются по фактическому маппингу.
            await env.RefreshNodePortsAsync(node, stopped);
            using var fresh = env.CreateEtcdNodeApiClient(node);
            using var health = await EtcdNodeLiveLeaderEnvironment.WaitHealthReadyAsync(fresh, stopped);
            health.StatusCode.Should().Be(HttpStatusCode.OK);
            var etcdDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < etcdDeadline)
            {
                var status = await env.Gateway.StatusAsync(env.EndpointOf(node), stopped);
                if (status.IsSuccess) break;
                await Task.Delay(500, stopped);
            }
            (await env.Gateway.StatusAsync(env.EndpointOf(node), stopped)).IsSuccess
                .Should().BeTrue("etcd of the stopped-then-restarted external node is reachable again on the fresh mapped port");
        }
    }

    private static async Task<(IReadOnlyList<EtcdNodesParser.UsedName> Used, IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes)> ReadNodesAsync(
        EtcdNodeLiveLeaderEnvironment env, CancellationToken ct)
    {
        var range = await env.Gateway.RangeAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, ct);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        var kvs = range.Value ?? [];
        return (EtcdNodesParser.ParseUsed(kvs), EtcdNodesParser.Parse(kvs));
    }

    private static async Task<IReadOnlyList<EtcdNodesParser.UsedName>> UsedNamesAsync(
        EtcdNodeLiveLeaderEnvironment env, CancellationToken ct)
        => (await ReadNodesAsync(env, ct)).Used;

    private bool IsOwnManagedName(string name)
        => EtcdNodeName.TryParse(name, out var parts) && parts.InstallationId == env.InstallationId;
}
