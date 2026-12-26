using System.Globalization;
using System.Text.Json;
using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;

namespace DataCluster.EtcdNode.IntegrationTests.Supervision;

// Q1-a (живой лидер): остановленный managed-контейнер заменяется ПОЛНОСТЬЮ —
// member remove старого → новый member-ID и новое случайное <n> в имени
// etcd-node-<i>-<n> → новый container ID и новые тома → RUNNING → очистка
// tombstone/реестра; пароль доставляется новому агенту.
[Collection(EtcdNodeLiveLeaderCollection.Name)]
public sealed class StopRepairLiveTests(EtcdNodeLiveLeaderEnvironment env)
{
    [Fact]
    public async Task StopManaged_FullReplacement_NewMemberAndContainer_OldDeleted()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            // 1. Декларация N=1: живой лидер создаёт один managed-узел.
            var put = await env.PutAsync(EtcdDomainKeys.ConfigKey,
                EtcdConfigJson.Serialize(1, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            put.IsSuccess.Should().BeTrue(put.Error?.Message);

            // 2. Ожидание managed-узла (существующий бюджет 3 шага × 30 с, шаг 1 с).
            ManagedMember? oldMember = null;
            for (var step = 0; step < 3 && oldMember is null; step++)
            {
                var stepDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
                while (DateTimeOffset.UtcNow < stepDeadline)
                {
                    var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
                    if (members.IsSuccess)
                    {
                        var (used, nodes) = await ReadNodesAsync(env, ct);
                        var (managed, _) = EtcdContourMembers.Build(members.Value, used, env.InstallationId);
                        if (managed.Count == 1)
                        {
                            var candidate = managed[0];
                            if (!candidate.Member.IsLearner
                                && EtcdNodeName.TryParse(candidate.Name, out var parts)
                                && parts.InstallationId == env.InstallationId
                                && used.Any(u => u.Name == candidate.Name && u.NodeId == candidate.NodeId
                                    && u.ModRevision == candidate.CreatedRevision)
                                && nodes.Any(n => n.NodeId == candidate.NodeId
                                    && n.State == ManagedNodeStates.Running
                                    && n.PlacedOn is { Length: > 0 }))
                            {
                                oldMember = candidate;
                                break;
                            }
                        }
                    }
                    await Task.Delay(1000, ct);
                }
            }
            oldMember.Should().NotBeNull(
                "live leader did not converge to one voting managed member within 3 steps of 30 s");

            var old = oldMember!;
            EtcdNodeName.TryParse(old.Name, out var oldParts).Should().BeTrue();
            var oldNodeId = oldParts.NodeId.ToString("x16", CultureInfo.InvariantCulture);
            var oldName = old.Name;
            var oldMemberId = old.Member.Id;
            var oldCreatedRevision = old.CreatedRevision;
            oldNodeId.Should().Be(old.NodeId);

            var oldDataVolume = $"{oldName}-data";
            var oldSnapshotsVolume = $"{oldName}-snapshots";
            var volumesBeforeStop = await VolumeNamesAsync(env);
            volumesBeforeStop.Should().Contain(new[] { oldDataVolume, oldSnapshotsVolume },
                $"old managed volumes must exist before stop: {oldName}");
            var oldDataCreatedAt = await VolumeCreatedAtAsync(env, oldDataVolume);
            var oldSnapshotsCreatedAt = await VolumeCreatedAtAsync(env, oldSnapshotsVolume);
            oldDataCreatedAt.Should().NotBeNull($"volume {oldDataVolume} must have CreatedAt");
            oldSnapshotsCreatedAt.Should().NotBeNull($"volume {oldSnapshotsVolume} must have CreatedAt");

            // 3. Политика перезапуска, container ID, running, since_unix старого ключа.
            var oldPolicy = (await InspectAsync(env, oldName, "{{.HostConfig.RestartPolicy.Name}}")).Trim();
            oldPolicy.Should().BeOneOf(new[] { "", "no" },
                $"managed {oldName} must have no docker restart policy");
            var beforeId = (await InspectAsync(env, oldName, "{{.Id}}")).Trim();
            (await InspectAsync(env, oldName, "{{.State.Running}}")).Trim()
                .Should().Be("true", $"managed {oldName} must be running before stop");

            // N29: новый ключ имеет новое имя, поэтому достаточно since_unix >=
            // thresholdUnix (новая запись может прийти в ту же секунду).
            var oldApi = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{oldName}");
            long? oldSince = oldApi.IsSuccess && oldApi.Value is { } oldApiKv
                ? TrySinceUnix(oldApiKv.Value)
                : null;
            var stopUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var thresholdUnix = oldSince ?? stopUnix;

            // 4. docker stop; N8: не проверяем Running=false немедленным inspect —
            // тик замены может уже удалить старый и создать новый контейнер.
            await env.DockerCliAsync($"stop {oldName}");

            // 5. Ожидание полной замены (существующий бюджет 3 шага × 30 с, шаг 1 с).
            Replacement? replaced = null;
            for (var step = 0; step < 3 && replaced is null; step++)
            {
                var stepDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
                while (DateTimeOffset.UtcNow < stepDeadline)
                {
                    replaced = await TryReadReplacementAsync(env, ct, oldMemberId, oldName, oldNodeId,
                        beforeId, oldDataVolume, oldSnapshotsVolume, volumesBeforeStop, stopUnix);
                    if (replaced is not null) break;
                    await Task.Delay(1000, ct);
                }
            }
            replaced.Should().NotBeNull(
                $"full replacement of {oldName} did not converge within 3 steps of 30 s");
            var r = replaced!;

            r.Member.Member.Id.Should().NotBe(oldMemberId, "old member must be removed and a new member added");
            r.Member.CreatedRevision.Should().BeGreaterThan(oldCreatedRevision,
                "new /etcd/nodes/used/<name> entry must have a higher ModRevision");
            r.NodeId.Should().NotBe(oldNodeId, "new random 64-bit <n> must differ from old <n>");
            r.Name.Should().NotBe(oldName, "new managed name must differ from old name");
            r.Member.Member.IsLearner.Should().BeFalse("new managed member must be voting");
            r.AfterId.Should().NotBe(beforeId, "new container ID must differ from old container ID");
            r.NewState.Should().Be(ManagedNodeStates.Running, "new node state must be RUNNING");
            r.NewPlacedOn.Should().NotBeNullOrEmpty("new node placed_on must be set");
            r.UsedNewValue.Should().Be(r.NodeId, "/etcd/nodes/used/<newName> value must equal <newN>");
            r.UsedNewModRevision.Should().Be(r.Member.CreatedRevision,
                "/etcd/nodes/used/<newName> ModRevision must equal new member CreatedRevision");
            var minCreated = DateTimeOffset.FromUnixTimeSeconds(stopUnix).AddSeconds(-2);
            r.NewDataCreatedAt.Should().BeOnOrAfter(minCreated,
                $"new volume {r.Name}-data must be created after stop (UTC tolerance ≤2 s)");
            r.NewSnapshotsCreatedAt.Should().BeOnOrAfter(minCreated,
                $"new volume {r.Name}-snapshots must be created after stop (UTC tolerance ≤2 s)");
            r.MountsContainNewVolumes.Should().BeTrue(
                $"new container {r.Name} must mount its own data/snapshots volumes");
            r.PortBindingsCount.Should().Be("0",
                $"new container {r.Name} must not publish host ports (HostConfig.PortBindings)");
            r.PortsJson.Should().NotContain("HostPort",
                $"new container {r.Name} must not publish host ports (NetworkSettings.Ports)");
            r.RestartPolicy.Should().BeOneOf(new[] { "", "no" },
                $"new container {r.Name} must have no docker restart policy");
            r.ForeignVolumesIntact.Should().BeTrue("foreign/unattributed volumes of this installation must not be touched");

            // Записи состояния/реестра по прямым ключам + отсутствие tombstone/used старого.
            var stateKv = await env.GetAsync(EtcdDomainKeys.StateKey(r.NodeId));
            stateKv.IsSuccess.Should().BeTrue(stateKv.Error?.Message);
            stateKv.Value?.Value.Trim('"').Should().Be(ManagedNodeStates.Running,
                $"/etcd/nodes/{r.NodeId}/state must be RUNNING");
            var placedKv = await env.GetAsync(EtcdDomainKeys.PlacedOnKey(r.NodeId));
            placedKv.Value?.Value.Trim('"').Should().NotBeNullOrEmpty(
                $"/etcd/nodes/{r.NodeId}/placed_on must be set");
            var usedKv = await env.GetAsync(EtcdDomainKeys.UsedNameKey(r.Name));
            usedKv.Value?.Value.Trim('"').Should().Be(r.NodeId,
                $"/etcd/nodes/used/{r.Name} must equal <newN>");
            usedKv.Value?.ModRevision.Should().Be(r.Member.CreatedRevision,
                $"/etcd/nodes/used/{r.Name} ModRevision must equal new CreatedRevision");
            var oldStateKv = await env.GetAsync(EtcdDomainKeys.StateKey(oldNodeId));
            oldStateKv.Value.Should().BeNull("tombstone REMOVING of old <n> must be deleted after successful replacement");
            var oldUsedKv = await env.GetAsync(EtcdDomainKeys.UsedNameKey(oldName));
            oldUsedKv.Value.Should().BeNull("old /etcd/nodes/used/<oldName> must be deleted after successful replacement");

            // N2: state == RUNNING не доказывает доставку пароля. Ждём реального
            // подтверждения агентом: /etcd/api/<newName> с since_unix >= thresholdUnix
            // (3 шага × 30 с, с учётом TTL 15 с старого lease и scanIntervalSec=1).
            long? newSince = null;
            for (var step = 0; step < 3 && newSince is null; step++)
            {
                var stepDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
                while (DateTimeOffset.UtcNow < stepDeadline)
                {
                    var api = await env.GetAsync($"{EtcdDomainKeys.ApiPrefix}{r.Name}");
                    if (api.IsSuccess && api.Value is { } kv)
                    {
                        var since = TrySinceUnix(kv.Value);
                        if (since is { } value && value >= thresholdUnix)
                        {
                            newSince = value;
                            break;
                        }
                    }
                    await Task.Delay(1000, ct);
                }
            }
            newSince.Should().NotBeNull(
                $"new agent at {r.Name} did not publish /etcd/api/{r.Name} with since_unix >= {thresholdUnix} within 3 steps of 30 s");
        }
        catch
        {
            // N19: при падении destructive cleanup не выполняется; фикстура
            // сохраняет контейнеры/тома/сеть и снимает телеметрию.
            env.MarkFailed();
            throw;
        }

        // 6. Destructive cleanup — только после успешного прохождения try/catch.
        // Сначала снимаем декларацию /etcd/config (иначе живой лидер по
        // MembershipProcess.cs:102–103 снова добавляет managed-члена на место
        // удалённого), но сохраняем /etcd/nodes/used/: EtcdContourMembers.Build
        // видит managed только по записи в реестре used, поэтому удаление
        // /etcd/nodes/ раньше цикла MemberRemoveAsync оставляло в raft
        // голосующих «призраков» с уже удалёнными контейнерами.
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.ConfigKey, prefix: false, ct);
        var cleanupDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < cleanupDeadline)
        {
            var list = await env.Gateway.MemberListAsync(env.Endpoint, ct);
            if (!list.IsSuccess) { await Task.Delay(500, ct); continue; }
            var (used, _) = await ReadNodesAsync(env, ct);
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
        leftManaged.Should().BeEmpty("managed members must be removed from raft before container cleanup");
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, prefix: true, ct);
        await env.CleanupOwnManagedObjectsAsync(ct);
        await env.Gateway.DeleteAsync(env.Endpoint, EtcdDomainKeys.WorkKey, prefix: false, ct);
        var finalMembers = await env.Gateway.MemberListAsync(env.Endpoint, ct);
        finalMembers.IsSuccess.Should().BeTrue(finalMembers.Error?.Message);
        finalMembers.Value.SelectMany(m => m.PeerUrls)
            .Where(url => EtcdNodeName.TryParsePeerUrl(url, out var parts)
                          && parts.InstallationId == env.InstallationId)
            .Should().BeEmpty("own managed peer URLs must not remain in raft after teardown");
    }

    private sealed record Replacement(
        ManagedMember Member, string NodeId, string Name, string AfterId,
        string RestartPolicy, string PortBindingsCount, string PortsJson,
        DateTimeOffset NewDataCreatedAt, DateTimeOffset NewSnapshotsCreatedAt,
        bool MountsContainNewVolumes, bool ForeignVolumesIntact,
        string NewState, string NewPlacedOn, string UsedNewValue, ulong UsedNewModRevision);

    private static async Task<Replacement?> TryReadReplacementAsync(
        EtcdNodeLiveLeaderEnvironment env, CancellationToken ct,
        ulong oldMemberId, string oldName, string oldNodeId, string beforeId,
        string oldDataVolume, string oldSnapshotsVolume,
        IReadOnlyList<string> volumesBeforeStop, long stopUnix)
    {
        var members = await env.Gateway.MemberListAsync(env.Endpoint, ct);
        if (!members.IsSuccess) return null;
        if (members.Value.Any(m => m.Id == oldMemberId)) return null;

        var (used, nodes) = await ReadNodesAsync(env, ct);
        var (managed, _) = EtcdContourMembers.Build(members.Value, used, env.InstallationId);
        if (managed.Count != 1) return null;
        var candidate = managed[0];
        if (candidate.Member.IsLearner) return null;
        if (!EtcdNodeName.TryParse(candidate.Name, out var parts)
            || parts.InstallationId != env.InstallationId) return null;
        var newNodeId = candidate.NodeId;
        var newName = candidate.Name;
        if (newName == oldName || newNodeId == oldNodeId) return null;
        if (!used.Any(u => u.Name == newName && u.NodeId == newNodeId
                && u.ModRevision == candidate.CreatedRevision)) return null;
        // Tombstone REMOVING по <oldNodeId> и /etcd/nodes/used/<oldName> удалены
        // после успешного нового члена (CleanupOrphanKeysAsync).
        if (nodes.Any(n => n.NodeId == oldNodeId)) return null;
        if (used.Any(u => u.NodeId == oldNodeId || u.Name == oldName)) return null;
        var nodeState = nodes.FirstOrDefault(n => n.NodeId == newNodeId);
        if (nodeState is null || nodeState.State != ManagedNodeStates.Running
            || nodeState.PlacedOn is not { Length: > 0 }) return null;

        if (!await ObjectExistsAsync(env, $"inspect --format \"{{{{.Id}}}}\" {newName}")) return null;
        var afterId = (await InspectAsync(env, newName, "{{.Id}}")).Trim();
        if (afterId == beforeId) return null;
        if ((await InspectAsync(env, newName, "{{.State.Running}}")).Trim() != "true") return null;
        if (await ObjectExistsAsync(env, $"inspect --format \"{{{{.Id}}}}\" {beforeId}")) return null;
        if (await ObjectExistsAsync(env, $"inspect --format \"{{{{.Id}}}}\" {oldName}")) return null;

        var newDataVolume = $"{newName}-data";
        var newSnapshotsVolume = $"{newName}-snapshots";
        var createdData = await VolumeCreatedAtAsync(env, newDataVolume);
        var createdSnapshots = await VolumeCreatedAtAsync(env, newSnapshotsVolume);
        if (createdData is null || createdSnapshots is null) return null;
        var minCreated = DateTimeOffset.FromUnixTimeSeconds(stopUnix).AddSeconds(-2);
        if (createdData < minCreated || createdSnapshots < minCreated) return null;
        if (await ObjectExistsAsync(env, $"volume inspect --format \"{{{{.Name}}}}\" {oldDataVolume}")) return null;
        if (await ObjectExistsAsync(env, $"volume inspect --format \"{{{{.Name}}}}\" {oldSnapshotsVolume}")) return null;

        var volumesNow = await VolumeNamesAsync(env);
        var nowSet = volumesNow.ToHashSet(StringComparer.Ordinal);
        var foreignVolumesIntact = volumesBeforeStop
            .Where(v => v != oldDataVolume && v != oldSnapshotsVolume)
            .All(v => nowSet.Contains(v));
        var mountsJson = (await InspectAsync(env, newName, "{{json .Mounts}}")).Trim();
        var mountsContain = MountsContain(mountsJson, newDataVolume, newSnapshotsVolume);

        return new Replacement(
            candidate, newNodeId, newName, afterId,
            (await InspectAsync(env, newName, "{{.HostConfig.RestartPolicy.Name}}")).Trim(),
            (await InspectAsync(env, newName, "{{len .HostConfig.PortBindings}}")).Trim(),
            (await InspectAsync(env, newName, "{{json .NetworkSettings.Ports}}")).Trim(),
            createdData.Value, createdSnapshots.Value, mountsContain, foreignVolumesIntact,
            nodeState.State!, nodeState.PlacedOn!,
            used.First(u => u.Name == newName).NodeId, candidate.CreatedRevision);
    }

    private static Task<string> InspectAsync(EtcdNodeLiveLeaderEnvironment env, string name, string goFormat)
        => env.DockerCliAsync($"inspect --format \"{goFormat}\" {name}");

    private static async Task<bool> ObjectExistsAsync(EtcdNodeLiveLeaderEnvironment env, string args)
    {
        try
        {
            await env.DockerCliAsync(args);
            return true;
        }
        catch (ApplicationException e) when (IsMissingDockerObject(e.Message))
        {
            return false;
        }
    }

    private static bool IsMissingDockerObject(string message)
        => message.Contains("No such object", StringComparison.OrdinalIgnoreCase)
           || message.Contains("No such container", StringComparison.OrdinalIgnoreCase)
           || message.Contains("No such volume", StringComparison.OrdinalIgnoreCase);

    // Только тома своего installationId: чужой контур на хосте не попадает в снимок.
    private static async Task<IReadOnlyList<string>> VolumeNamesAsync(EtcdNodeLiveLeaderEnvironment env)
        => (await env.DockerCliAsync(
            $"volume ls --filter name=etcd-node-{env.InstallationIdHex}- --format \"{{{{.Name}}}}\""))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // docker volume inspect --format "{{.CreatedAt}}" → "YYYY-MM-DD HH:mm:ss.fff +0000 UTC".
    private static async Task<DateTimeOffset?> VolumeCreatedAtAsync(EtcdNodeLiveLeaderEnvironment env, string volume)
    {
        try
        {
            var raw = (await env.DockerCliAsync(
                $"volume inspect --format \"{{{{.CreatedAt}}}}\" {volume}")).Trim();
            var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var candidate = parts.Length >= 3 ? $"{parts[0]} {parts[1]} {parts[2]}" : raw;
            return DateTimeOffset.TryParse(candidate, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var created)
                ? created
                : null;
        }
        catch (ApplicationException e) when (IsMissingDockerObject(e.Message))
        {
            return null;
        }
    }

    private static bool MountsContain(string mountsJson, string dataVolume, string snapshotsVolume)
    {
        try
        {
            using var doc = JsonDocument.Parse(mountsJson);
            var byDest = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("Destination", out var dest) && item.TryGetProperty("Name", out var name))
                    byDest[dest.GetString() ?? ""] = name.GetString() ?? "";
            }
            return byDest.TryGetValue("/etcd-data", out var data) && data == dataVolume
                   && byDest.TryGetValue("/snapshots", out var snapshots) && snapshots == snapshotsVolume;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static long? TrySinceUnix(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.TryGetProperty("since_unix", out var since)
                   && since.TryGetInt64(out var value)
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<(IReadOnlyList<EtcdNodesParser.UsedName> Used,
        IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes)> ReadNodesAsync(
        EtcdNodeLiveLeaderEnvironment env, CancellationToken ct)
    {
        var range = await env.Gateway.RangeAsync(env.Endpoint, EtcdDomainKeys.NodesPrefix, ct);
        range.IsSuccess.Should().BeTrue(range.Error?.Message);
        var kvs = range.Value ?? [];
        return (EtcdNodesParser.ParseUsed(kvs), EtcdNodesParser.Parse(kvs));
    }
}
