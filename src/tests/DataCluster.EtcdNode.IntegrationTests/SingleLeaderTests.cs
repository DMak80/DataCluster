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
        var managedKs = new List<int>();
        try
        {
            // S3-цель есть — слепок лидера выгружается (state=OK).
            await env.SeedEtcdBackupClusterAsync();
            // Декларация N=2: живой лидер-агент (владелец /etcd/leader) сам
            // создаёт два managed-контейнера etcd-node-<k> с полной конфигурацией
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
                        var (managed, _) = EtcdContourMembers.Build(members.Value);
                        managedKs = managed.Where(m => m.K is >= 1 and <= 7).Select(m => m.K).Distinct().ToList();
                        if (managed.Count >= 2 && managed.All(m => !m.Member.IsLearner))
                        {
                            var statesOk = true;
                            foreach (var k in managedKs)
                            {
                                var st = await env.GetAsync(EtcdDomainKeys.StateKey(k));
                                if (st.Value?.Value.Trim('"') != ManagedNodeStates.Running) statesOk = false;
                            }
                            if (statesOk) { converged = true; break; }
                        }
                    }
                    await Task.Delay(1000, ct);
                }
            }
            converged.Should().BeTrue(
                $"live leader agent did not converge membership to N=2 within 3 steps of 30 s (managed ks: {string.Join(",", managedKs)})");

            var finalMembers = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            var (finalManaged, _) = EtcdContourMembers.Build(finalMembers.Value);
            finalManaged.Should().HaveCountGreaterThanOrEqualTo(2, "the live leader agent reconciled membership to N=2");
            finalManaged.Should().OnlyContain(m => !m.Member.IsLearner);
            finalManaged.Select(m => m.Member.Name).Should().OnlyContain(n => n != null && n.StartsWith("etcd-node-", StringComparison.Ordinal));
            managedKs = finalManaged.Select(m => m.K).ToList();
            // N24/N8: managed-узлы НЕ публикуют портов на хост (только
            // внутренняя docker-сеть): PortBindings и NetworkSettings.Ports пусты.
            foreach (var k in managedKs)
            {
                var bindings = await env.DockerCliAsync(
                    $"inspect --format \"{{{{len .HostConfig.PortBindings}}}}\" etcd-node-{k}");
                bindings.Trim().Should().Be("0",
                    $"etcd-node-{k} must not publish any host ports (HostConfig.PortBindings)");
                var portsJson = await env.DockerCliAsync(
                    $"inspect --format \"{{{{json .NetworkSettings.Ports}}}}\" etcd-node-{k}");
                portsJson.Trim().Should().NotContain("HostPort",
                    $"etcd-node-{k} must have no published host ports (NetworkSettings.Ports): {portsJson.Trim()}");
            }

            // Один клейм /etcd/leader; его держатель — агент одного из узлов
            // контура; статус слепков пишет тот же лидер (один процесс на узел).
            var leaderKv = (await env.GetAsync(EtcdDomainKeys.LeaderKey)).Value;
            leaderKv.Should().NotBeNull();
            leaderKv!.Value.Should().Contain("\"instance\":\"node");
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
            // N20: сначала прекращаем доводку/repair живого лидера (снимаем декларацию
            // и листы узлов), затем выводим managed-членов из raft через живой endpoint
            // с ретраями до пустого managed-набора, и только после этого own-only
            // сносим свои контейнеры/тома и проверяем их отсутствие. Обратный порядок
            // (сначала контейнеры) оставлял бы мёртвых voting-членов в общем контуре
            // и давал гонку RepairAsync.
            await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
            await env.Gateway.DeleteAsync(env.Endpoint, "/etcd/nodes/", prefix: true, ct);
            var cleanupDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < cleanupDeadline)
            {
                var list = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                if (!list.IsSuccess) { await Task.Delay(500, ct); continue; }
                var (managed, _) = EtcdContourMembers.Build(list.Value);
                if (managed.Count == 0) break;
                foreach (var m in managed)
                    await env.Gateway.MemberRemoveAsync(env.Endpoint, m.Member.Id, ct);
                await Task.Delay(500, ct);
            }
            var afterRemoval = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            afterRemoval.IsSuccess.Should().BeTrue(afterRemoval.Error?.Message);
            var (leftManaged, _) = EtcdContourMembers.Build(afterRemoval.Value);
            leftManaged.Should().BeEmpty("managed members must be removed from raft before container cleanup (N20)");
            await env.CleanupOwnManagedObjectsAsync(ct);
            await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.WorkKey, prefix: false, ct);
        }
    }

    [Fact]
    public async Task RestartApi_ExternalNode_Returns202_GracefullyStopsAndPolicyRestartsContainer()
    {
        var ct = TestContext.Current.CancellationToken;
        var node = env.NodeName(1);
        using var client = env.CreateApiClient(node);
        // Plain-политика как у поставки: контейнер должен перезапускаться при
        // естественном выходе PID1 (supervisord), но НЕ при явном docker stop.
        await env.DockerCliAsync($"update --restart unless-stopped {node}");
        var beforeId = (await env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {node}")).Trim();
        var beforeStarted = (await env.DockerCliAsync($"inspect --format \"{{{{.State.StartedAt}}}}\" {node}")).Trim();

        using var response = await client.PostAsync("/api/restart", content: null, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        // Агент шлёт SIGTERM PID1 supervisord (IContainerShutdown) → supervisord
        // штатно гасит etcd и агента → контейнер выходит сам → политика
        // unless-stopped поднимает тот же контейнер; новый запуск и снова живой /healthz.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var restarted = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var started = (await env.DockerCliAsync($"inspect --format \"{{{{.State.StartedAt}}}}\" {node}")).Trim();
            var running = (await env.DockerCliAsync($"inspect --format \"{{{{.State.Running}}}}\" {node}")).Trim();
            if (started != beforeStarted && running == "true") { restarted = true; break; }
            await Task.Delay(500, ct);
        }
        restarted.Should().BeTrue("POST /api/restart must gracefully stop the container so Docker policy restarts it (N40)");
        var sameId = (await env.DockerCliAsync($"inspect --format \"{{{{.Id}}}}\" {node}")).Trim();
        sameId.Should().Be(beforeId, "restart policy starts the same container (agent and etcd) again");
        // Docker Desktop после policy-рестарта может выделить новые host-порты —
        // клиент и endpoint'ы пересобираются по фактическому маппингу.
        await env.RefreshNodePortsAsync(node, ct);
        using var fresh = env.CreateApiClient(node);
        using var health = await EtcdNodeLiveLeaderEnvironment.WaitHealthReadyAsync(fresh, ct);
        health.StatusCode.Should().Be(HttpStatusCode.OK);
        var etcdDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < etcdDeadline)
        {
            var status = await env.Gateway.StatusAsync(env.Endpoint, ct);
            if (status.IsSuccess) break;
            await Task.Delay(500, ct);
        }
        (await env.Gateway.StatusAsync(env.Endpoint, ct)).IsSuccess
            .Should().BeTrue("etcd of the restarted container is reachable again on the fresh mapped port");
    }
}
