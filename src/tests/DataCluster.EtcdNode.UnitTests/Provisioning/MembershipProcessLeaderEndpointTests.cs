using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using DataCluster.Shared.Etcd.Coordination;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Мутирующие member-RPC (add learner/remove/promote) при включённом auth
// адресуются клиентскому URL лидера etcd (arch/etcdnode/05-membership.md §6):
// etcd v3.5.21 теряет контекст аутентификации при переадресации promote с
// follower'а на лидера по peer-каналу («auth: user name is empty»). Лидер
// определяется по LeaderMemberId из /v3/maintenance/status → член member list →
// его ClientUrls[0]; лидер не определён/недоступен — transient-ошибка тика,
// без fallback на localhost. Чтения (member list, status, KV) — с localhost.
// Полная замена члена (Q1-a): member remove → tombstone REMOVING, новое случайное имя,
// откаты, классификация absent/transient/permanent.
public class MembershipProcessLeaderEndpointTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string LeaderUrl = "http://etcd-seed:2379";
    private const ushort Install = 0x00a3;
    // Префикс сертов managed-узлов (00-etcd-contract.md §1); константа в тесте,
    // чтобы красная фаза на базовом коммите была ассертом, а не ошибкой компиляции.
    private const string NodeCertPrefix = "/workers/api_tls/servers/etcdnode/";

    // Серт узла для имитации активации постоянного серта агентом после promote
    // (a-membership.md:144–146, 01-agent.md §4).
    private static readonly Lazy<(string CertPem, string Thumbprint)> AgentCert = new(() =>
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa("leader-endpoint-unit-ca");
        var (certPem, _) = TestPki.IssueCertificate(caPem, caKeyPem, Name(1));
        return (certPem, ApiTlsValidator.Thumbprint(certPem));
    });

    private static string NodeId(int k) => k.ToString("x16", CultureInfo.InvariantCulture);
    private static string Name(int k) => EtcdNodeName.Format(Install, (ulong)k);

    private static EtcdProvisioningOptions Options() => new(
        "Plain", "contour-net", "img", "local", 100, 300, 15,
        new Dictionary<string, string>(),
        new ApiTlsMaterial("cert", "key", "ca", "client-cert", "client-key"))
    {
        InstallationId = Install,
    };

    private static EtcdMember ExternalSeed(params string[] clientUrls)
        => new(1, "etcd-seed", ["http://etcd-seed:2380"],
            clientUrls.Length > 0 ? clientUrls : [LeaderUrl], false);

    private static EtcdMember Managed(int k, ulong id, bool learner = false, params string[] clientUrls)
    {
        var name = Name(k);
        return new(id, name, [$"http://{name}:2380"],
            clientUrls.Length > 0 ? clientUrls : [$"http://{name}:2379"], learner);
    }

    private sealed class RecordingDelivery : IEtcdNodePasswordDelivery
    {
        public List<string> Delivered { get; } = [];
        public bool Fail { get; set; }
        public Action? OnDeliver { get; set; }

        public Task<Result> DeliverAndConfirmAsync(string nodeName, ILoopProgress? progress, CancellationToken ct)
        {
            Delivered.Add(nodeName);
            OnDeliver?.Invoke();
            return Task.FromResult(Fail
                ? Result.Failed(new ApplicationException("password delivery failed"))
                : Result.Success());
        }

        public Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    private sealed class RunningDriver : IEtcdNodeDriver
    {
        public Func<string, Result<EtcdNodeInspection?>>? InspectOverride { get; set; }
        public Func<EtcdNodeSpec, Result>? EnsureOverride { get; set; }
        public List<EtcdNodeSpec> Ensured { get; } = [];
        public List<(string Name, bool RemoveVolume)> Removed { get; } = [];
        // Общий с шлюзом журнал порядка операций (выпуск серта → EnsureNodeAsync, A5).
        public List<string> Operations { get; set; } = [];
        // Защита ключей только по активным/запущенным объектам (решение №5).
        public Func<ushort, CancellationToken, Result<IReadOnlyList<string>>>? RunningNodeIdsOverride { get; set; }
        public Func<ushort, CancellationToken, Result<IReadOnlyList<string>>>? ListNodeObjectsOverride { get; set; }

        public Task<Result<IReadOnlyList<string>>> GetSwarmNodesAsync(CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)["local"]));

        public Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
        {
            Operations.Add("EnsureNodeAsync");
            Ensured.Add(spec);
            return Task.FromResult(EnsureOverride?.Invoke(spec) ?? Result.Success());
        }

        public Task<Result> RemoveNodeAsync(string nodeName, bool removeVolume, CancellationToken ct)
        {
            Removed.Add((nodeName, removeVolume));
            return Task.FromResult(Result.Success());
        }

        public Task<Result<EtcdNodeInspection?>> InspectNodeAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(InspectOverride is { } inspect
                ? inspect(nodeName)
                : Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: true)));

        public Task<Result<IReadOnlyList<string>>> ListNodeObjectsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(ListNodeObjectsOverride?.Invoke(installationId, ct)
                ?? Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[]));

        public Task<Result<IReadOnlyList<string>>> ListRunningNodeIdsAsync(ushort installationId, CancellationToken ct)
            => Task.FromResult(RunningNodeIdsOverride is { } running
                ? running(installationId, ct)
                : Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[]));

        public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct)
            => Task.FromResult(Result.Success());
    }

    // Шлюз-рекордер: запоминает endpoint каждой мутации member-API; чтения и
    // KV-операции — на словаре (журнал /etcd/work, state-листы, конфиг).
    private sealed class RecordingGateway : IEtcdGateway
    {
        private ulong _nextMemberId = 100;

        public Dictionary<string, string> Store { get; } = [];
        public List<EtcdMember> Members { get; } = [];
        public ulong? LeaderId { get; set; }
        public List<string> Operations { get; } = [];
        public List<string> StatusEndpoints { get; } = [];
        public bool FailCertPut { get; set; }
        public List<(string Endpoint, IReadOnlyList<string> PeerUrls, bool IsLearner, string? Name)> MemberAddCalls { get; } = [];
        public List<(string Endpoint, ulong MemberId)> MemberPromoteCalls { get; } = [];
        public List<(string Endpoint, ulong MemberId)> MemberRemoveCalls { get; } = [];
        public Func<string, ulong, Result>? PromoteOverride { get; set; }
        public Func<string, ulong, Result>? MemberRemoveOverride { get; set; }
        public Func<string, IReadOnlyList<string>, bool, string?, Result<EtcdMember>>? MemberAddOverride { get; set; }
        public Func<string, Result<EtcdStatusPayload>>? StatusOverride { get; set; }
        public bool SimulateAgentFactsAfterPromote { get; set; }

        public RecordingGateway()
        {
            // Текущий реестр /etcd/nodes/used/ для всех фиксированных тестовых узлов:
            // значение ключа — <n> (16 hex), ModRevision = CreatedRevision.
            for (var k = 1; k <= 7; k++)
                Store[EtcdDomainKeys.UsedNameKey(Name(k))] = NodeId(k);
        }

        // Текущий реестр /etcd/nodes/used/ для фиксированных тестовых узлов.
        public void SeedUsed(params int[] ks)
        {
            foreach (var k in ks)
                Store[EtcdDomainKeys.UsedNameKey(Name(k))] = NodeId(k);
        }

        public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        {
            var succeeded = req.Compare.All(c => c.Target switch
            {
                TxnTarget.Version => c.Pred == TxnPredicate.Equal
                    ? !Store.ContainsKey(c.Key) && c.Num == 0
                    : Store.ContainsKey(c.Key),
                TxnTarget.Value => Store.TryGetValue(c.Key, out var v) && v == c.Arg,
                TxnTarget.ModRevision => true,
                _ => false,
            });
            if (succeeded)
                foreach (var op in req.Success)
                    switch (op)
                    {
                        case TxnOp.Put put:
                            Store[put.Key] = put.Value;
                            break;
                        case TxnOp.Delete del:
                            var keys = Store.Keys
                                .Where(k => del.Prefix
                                    ? k.StartsWith(del.Key, StringComparison.Ordinal)
                                    : k == del.Key)
                                .ToArray();
                            foreach (var key in keys) Store.Remove(key);
                            break;
                    }
            return Task.FromResult(Result<TxnResult>.Success(new TxnResult(succeeded)));
        }

        public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<Kv>>.Success((IReadOnlyList<Kv>)Store
                .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => new Kv(p.Key, p.Value, 1)).ToList()));

        public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
            => Task.FromResult(Result<Kv?>.Success(
                Store.TryGetValue(key, out var value) ? new Kv(key, value, 1) : null));

        public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        {
            if (key.StartsWith(NodeCertPrefix, StringComparison.Ordinal))
            {
                Operations.Add($"{key} put");
                if (FailCertPut)
                    return Task.FromResult(Result.Failed(
                        new ApplicationException($"node server cert put failed: {key}")));
            }
            Store[key] = value;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
        {
            var keys = Store.Keys
                .Where(k => prefix ? k.StartsWith(keyOrPrefix, StringComparison.Ordinal) : k == keyOrPrefix)
                .ToArray();
            foreach (var key in keys)
                Store.Remove(key);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        {
            StatusEndpoints.Add(endpoint);
            if (StatusOverride is { } overrideStatus)
                return Task.FromResult(overrideStatus(endpoint));
            // Health-проба созданного узла в EtcdNodeProvisioner — узел «поднят».
            if (endpoint.StartsWith("http://etcd-node-", StringComparison.Ordinal))
                return Task.FromResult(Result<EtcdStatusPayload>.Success(
                    new EtcdStatusPayload("unit", null, null, null, null, null)));
            return Task.FromResult(Result<EtcdStatusPayload>.Success(
                new EtcdStatusPayload(null, null, LeaderId, null, null, null)));
        }

        public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
            => Task.FromResult(Result<IReadOnlyList<EtcdMember>>.Success((IReadOnlyList<EtcdMember>)Members.ToList()));

        public Task<Result<EtcdMember>> MemberAddAsync(
            string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        {
            MemberAddCalls.Add((endpoint, peerUrls, isLearner, name));
            if (MemberAddOverride is { } overrideAdd)
                return Task.FromResult(overrideAdd(endpoint, peerUrls, isLearner, name));
            var memberName = name ?? peerUrls[0]["http://".Length..].Split(':')[0];
            var added = new EtcdMember(
                ++_nextMemberId, memberName, peerUrls.ToList(), [$"http://{memberName}:2379"], isLearner);
            Members.Add(added);
            return Task.FromResult(Result<EtcdMember>.Success(added));
        }

        public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
        {
            MemberRemoveCalls.Add((endpoint, memberId));
            if (MemberRemoveOverride is { } overrideRemove)
                return Task.FromResult(overrideRemove(endpoint, memberId));
            Members.RemoveAll(m => m.Id == memberId);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        {
            MemberPromoteCalls.Add((endpoint, memberId));
            if (PromoteOverride is { } fail)
                return Task.FromResult(fail(endpoint, memberId));
            var index = Members.FindIndex(m => m.Id == memberId);
            if (index >= 0)
                Members[index] = Members[index] with { IsLearner = false };
            if (SimulateAgentFactsAfterPromote && index >= 0 && Members[index].Name is { Length: > 0 } name)
                SeedAgentCanonicalFacts(name);
            return Task.FromResult(Result.Success());
        }

        private void SeedAgentCanonicalFacts(string name)
        {
            Store[EtcdDomainKeys.NodeServerCertKey(name)] = ApiTlsJson.SerializeWorkerServer(
                new ApiTlsWorkerServerMaterial(AgentCert.Value.CertPem, "unit-key", 1, "etcdnode"));
            Store[EtcdDomainKeys.InstancesPrefix + name] = $"\"{name}\"";
            Store[EtcdDomainKeys.ApiPrefix + name] =
                $$"""{"url":"https://{{name}}:8080","instance":"{{name}}","since_unix":1,"cert_thumbprint":"{{AgentCert.Value.Thumbprint}}"}""";
        }

        public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private static MembershipProcess NewMembership(
        RecordingGateway gateway, RecordingDelivery? delivery = null, RunningDriver? driver = null,
        ApiTlsProcess? apiTls = null)
    {
        var options = Options();
        driver ??= new RunningDriver();
        driver.Operations = gateway.Operations;
        gateway.SimulateAgentFactsAfterPromote = true;
        var provisioner = new EtcdNodeProvisioner(driver, gateway, options);
        var journal = new EtcdWorkJournal(gateway, [Endpoint]);
        var claims = new ClaimStore("/etcd", [Endpoint], gateway, TimeProvider.System, instanceId: "unit-rig");
        return new MembershipProcess(
            gateway, [Endpoint], journal, driver, provisioner, claims, options,
            delivery ?? new RecordingDelivery(), null, apiTls);
    }

    private static void SeedProvisioningLearner(RecordingGateway gateway, ulong? leaderId)
    {
        gateway.LeaderId = leaderId;
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))] = $"\"{ManagedNodeStates.Provisioning}\"";
        gateway.Store[EtcdDomainKeys.PlacedOnKey(NodeId(1))] = "\"local\"";
        gateway.SeedUsed(1);
    }

    private static ManagedDeadFact StoppedFact(ManagedMember member, long? sinceUnix)
        => new(member, sinceUnix, EnvironmentMissing: true, ContainerNotRunning: true, DockerInspectionSucceeded: true);

    [Fact]
    public async Task AddAsync_MemberAddAndPromote_GoToLeaderClientUrl_NotLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberAddCalls.Should().ContainSingle("add learner — одна структурная операция за тик");
        gateway.MemberAddCalls[0].Endpoint.Should().Be(LeaderUrl,
            "member add learner — на клиентский URL лидера etcd (05-membership.md §6), не на localhost");
        gateway.MemberAddCalls[0].IsLearner.Should().BeTrue();
        var addedName = gateway.MemberAddCalls[0].Name!;
        EtcdNodeName.TryParse(addedName, out var parts).Should().BeTrue();
        parts.InstallationId.Should().Be(Install);
        gateway.MemberAddCalls[0].PeerUrls.Should().ContainSingle().Which.Should().Be($"http://{addedName}:2380");
        gateway.MemberPromoteCalls.Should().ContainSingle("promote — на клиентский URL лидера etcd, не на localhost");
        gateway.MemberPromoteCalls[0].Endpoint.Should().Be(LeaderUrl);
        gateway.MemberPromoteCalls[0].Endpoint.Should().NotBe(Endpoint);
        gateway.MemberPromoteCalls[0].MemberId
            .Should().Be(gateway.Members.Single(m => m.Name == addedName).Id);
        gateway.Store[EtcdDomainKeys.StateKey(parts.NodeId.ToString("x16", CultureInfo.InvariantCulture))]
            .Should().Be($"\"{ManagedNodeStates.Running}\"");
    }

    [Fact]
    public async Task AddAsync_PassesGeneratedNameToMemberAdd_AndWritesNodeStateAndUsedName()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var add = gateway.MemberAddCalls.Should().ContainSingle().Subject;
        add.Name.Should().NotBeNullOrEmpty();
        EtcdNodeName.TryParse(add.Name!, out var parts).Should().BeTrue();
        parts.InstallationId.Should().Be(Install);
        add.PeerUrls.Should().Equal($"http://{add.Name}:2380");
        var nodeId = parts.NodeId.ToString("x16", CultureInfo.InvariantCulture);
        // Ключи /etcd/nodes/<n>/{state,placed_on} и /etcd/nodes/used/<name>=<n>
        // пишутся ДО member add (00-etcd-contract.md §1, A5).
        gateway.Store.Should().ContainKey(EtcdDomainKeys.StateKey(nodeId))
            .WhoseValue.Should().Be($"\"{ManagedNodeStates.Running}\"");
        gateway.Store.Should().ContainKey(EtcdDomainKeys.PlacedOnKey(nodeId))
            .WhoseValue.Should().Be("\"local\"");
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(add.Name!))
            .WhoseValue.Should().Be(nodeId, "значение /etcd/nodes/used/<name> — <n>");
        gateway.Members.Should().ContainSingle(m => m.Name == add.Name && m.IsLearner == false);

        // CleanupOrphanKeysAsync (состав сошёлся): удаляет /etcd/nodes/<n>/{state,placed_on}
        // и /etcd/nodes/used/<name> для <n> без члена и без running-объекта;
        // защищают ТОЛЬКО running-объекты (stopped-контейнер и тома не защищают).
        var driver = new RunningDriver
        {
            RunningNodeIdsOverride = (_, _) => Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[NodeId(6)]),
            ListNodeObjectsOverride = (_, _) => Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)
            [
                Name(5), Name(5) + "-data", Name(4) + "-snapshots", Name(6),
            ]),
        };
        var cleanupMembership = NewMembership(gateway, driver: driver);
        foreach (var k in new[] { 4, 5, 6, 7 })
        {
            gateway.Store[EtcdDomainKeys.UsedNameKey(Name(k))] = NodeId(k);
            if (k != 4)
                gateway.Store[EtcdDomainKeys.StateKey(NodeId(k))] = $"\"{ManagedNodeStates.Running}\"";
            if (k != 4)
                gateway.Store[EtcdDomainKeys.PlacedOnKey(NodeId(k))] = "\"local\"";
        }

        var cleanup = await cleanupMembership.TickAsync([], ct);

        cleanup.IsSuccess.Should().BeTrue(cleanup.Error?.Message);
        foreach (var k in new[] { 4, 5, 7 })
        {
            gateway.Store.Should().NotContainKey(EtcdDomainKeys.UsedNameKey(Name(k)),
                $"used-ключ осиротевшего узла k={k} удалён");
            gateway.Store.Should().NotContainKey(EtcdDomainKeys.StateKey(NodeId(k)));
            gateway.Store.Should().NotContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(k)));
        }
        // Running-объект (NodeId(6)) защищает все три ключа; stopped-контейнер и тома — нет.
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(Name(6)));
        gateway.Store.Should().ContainKey(EtcdDomainKeys.StateKey(NodeId(6)));
        gateway.Store.Should().ContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(6)));
        driver.Removed.Should().BeEmpty("очистка ключей не сносит docker-объекты");
    }

    [Fact]
    public async Task RemoveAsync_Overflow_RemoveGoesToLeaderClientUrl_NotLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed()); // лидер etcd — external seed
        // Второй external — кворум-гвард remove (после вывода останется ≥ 3 членов).
        gateway.Members.Add(new EtcdMember(4, "etcd2", ["http://etcd2:2380"], ["http://etcd2:2379"], false));
        gateway.Members.Add(Managed(1, 2));
        gateway.Members.Add(Managed(2, 3));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle("перебор managed > N — вывод старейшего не-лидера");
        gateway.MemberRemoveCalls[0].Endpoint.Should().Be(LeaderUrl,
            "member remove — на клиентский URL лидера etcd (05-membership.md §6), не на localhost");
        gateway.MemberRemoveCalls[0].Endpoint.Should().NotBe(Endpoint);
        gateway.MemberRemoveCalls[0].MemberId.Should().Be(2);
        gateway.Members.Should().NotContain(m => m.Name == Name(1));
        // keepTombstone:false — CleanupKeysAsync удаляет state, placed_on и used сразу.
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.StateKey(NodeId(1)));
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(1)));
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.UsedNameKey(Name(1)));
    }

    [Fact]
    public async Task PromoteAsync_Resume_UsesLeaderClientUrl_NotLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 3);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(2, 3)); // лидер etcd — managed-член Name(2)
        gateway.Members.Add(Managed(1, 2, learner: true)); // доводим PROVISIONING-члена
        var delivery = new RecordingDelivery();
        var membership = NewMembership(gateway, delivery);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        delivery.Delivered.Should().ContainSingle().Which.Should().Be(Name(1));
        gateway.MemberPromoteCalls.Should().ContainSingle();
        gateway.MemberPromoteCalls[0].Endpoint.Should().Be($"http://{Name(2)}:2379",
            "promote — на ClientUrls[0] лидера etcd (managed-член), не на localhost");
        gateway.MemberPromoteCalls[0].Endpoint.Should().NotBe(Endpoint);
        gateway.MemberPromoteCalls[0].MemberId.Should().Be(2);
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Running}\"");
    }

    [Theory]
    [InlineData(null)] // лидера etcd нет (LeaderMemberId пуст)
    [InlineData(99UL)] // LeaderMemberId отсутствует в member list
    public async Task Promote_LeaderUndefined_Transient_NoMutationOnLocalhost(ulong? leaderId)
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(2, 3));
        gateway.Members.Add(Managed(1, 2, learner: true));
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("лидер etcd не определён — transient-ошибка тика (повтор следующим тиком)");
        gateway.MemberPromoteCalls.Should().BeEmpty("без fallback на localhost при неопределённом лидере");
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))]
            .Should().Be($"\"{ManagedNodeStates.Provisioning}\"", "узел остаётся PROVISIONING до promote");
    }

    [Fact]
    public async Task Promote_LeaderWithoutClientUrl_Transient_NoMutationOnLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 1);
        gateway.Members.Add(ExternalSeed(clientUrls: [""])); // client URL лидера пуст
        gateway.Members.Add(Managed(1, 2, learner: true));
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("client URL лидера не определён — transient-ошибка тика");
        gateway.MemberPromoteCalls.Should().BeEmpty("без fallback на localhost");
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Provisioning}\"");
    }

    [Fact]
    public async Task Promote_LeaderEndpointFails_Transient_NoLocalhostRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 1);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2, learner: true));
        gateway.PromoteOverride = (_, _) => Result.Failed(new ApplicationException("leader endpoint unavailable"));
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("отказ endpoint'а лидера — transient-ошибка тика");
        gateway.MemberPromoteCalls.Should().ContainSingle("promote пробуется только на URL лидера, без обхода localhost");
        gateway.MemberPromoteCalls[0].Endpoint.Should().Be(LeaderUrl);
        gateway.MemberPromoteCalls[0].Endpoint.Should().NotBe(Endpoint);
    }

    [Fact]
    public async Task Add_LeaderUndefined_Transient_NoMemberAddOnLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = null };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("лидер etcd не определён — member add не выполняется, transient-ошибка тика");
        gateway.MemberAddCalls.Should().BeEmpty("без fallback на localhost при неопределённом лидере");
        // Tombstone пишется по случайному <n> сгенерированного имени до member add.
        var stateKeys = gateway.Store.Keys
            .Where(k => k.StartsWith(EtcdDomainKeys.NodesPrefix, StringComparison.Ordinal)
                && k.EndsWith("/state", StringComparison.Ordinal))
            .ToList();
        stateKeys.Should().ContainSingle();
        gateway.Store[stateKeys[0]].Should().Be($"\"{ManagedNodeStates.Removing}\"",
            "tombstone member-add: имя не переиспользуется");
    }

    // --- Полная замена члена (Q1-a, N8/N11/N23/N26/N28) ---

    [Fact]
    public async Task Promote_NotInSync_KeepsMemberContainerAndVolumes_RetriesNextTick()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 3);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(2, 3)); // лидер etcd с ClientUrls $"http://{Name(2)}:2379"
        gateway.Members.Add(Managed(1, 2, learner: true));
        var driver = new RunningDriver
        {
            InspectOverride = _ => Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: true)),
        };
        gateway.PromoteOverride = (_, _) => Result.Failed(new ApplicationException("etcdserver: not-in-sync"));
        var membership = NewMembership(gateway, driver: driver);

        var first = await membership.TickAsync([], ct);

        first.IsSuccess.Should().BeFalse("not-in-sync — transient, ретрай следующим тиком");
        gateway.MemberRemoveCalls.Should().BeEmpty();
        driver.Removed.Should().BeEmpty();
        driver.Ensured.Should().BeEmpty();
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Provisioning}\"");

        gateway.PromoteOverride = null;
        var second = await membership.TickAsync([], ct);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Running}\"");
        gateway.MemberPromoteCalls.Should().HaveCount(2);
        gateway.MemberRemoveCalls.Should().BeEmpty();
        driver.Removed.Should().BeEmpty();
        gateway.MemberAddCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Resume_ProvisioningVotingLeader_StoppedContainer_DoesNotReplace_RetriesNextTick()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 2);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2)); // лидер etcd, voting, не learner
        var driver = new RunningDriver
        {
            InspectOverride = _ => Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: false)),
        };
        var membership = NewMembership(gateway, driver: driver);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeFalse("лидер не заменяется; повтор следующим тиком");
        gateway.MemberRemoveCalls.Should().BeEmpty();
        driver.Removed.Should().BeEmpty();
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Provisioning}\"");
    }

    [Theory]
    [InlineData("ensure")]
    [InlineData("delivery")]
    public async Task Rollback_AfterProvisioningFailure_KeepsTombstone_NextAddGetsFreshName(string failure)
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var driver = new RunningDriver();
        var delivery = new RecordingDelivery();
        if (failure == "ensure")
            driver.EnsureOverride = _ => Result.Failed(new ApplicationException("ensure failed"));
        else
            delivery.Fail = true;
        var membership = NewMembership(gateway, delivery, driver);

        var first = await membership.TickAsync([], ct);

        first.IsSuccess.Should().BeFalse("терминальный отказ контейнера/пароля → откат члена");
        gateway.MemberRemoveCalls.Should().ContainSingle()
            .Which.Should().Be((LeaderUrl, 101UL));
        var firstName = gateway.MemberAddCalls[0].Name!;
        EtcdNodeName.TryParse(firstName, out var firstParts).Should().BeTrue();
        var firstNodeId = firstParts.NodeId.ToString("x16", CultureInfo.InvariantCulture);
        driver.Removed.Should().ContainSingle().Which.Should().Be((firstName, true));
        gateway.Store[EtcdDomainKeys.StateKey(firstNodeId)].Should().Be($"\"{ManagedNodeStates.Removing}\"");
        gateway.Store.ContainsKey(EtcdDomainKeys.PlacedOnKey(firstNodeId)).Should().BeTrue("placed_on сохраняется до следующего имени");
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(firstName))
            .WhoseValue.Should().Be(firstNodeId);

        driver.EnsureOverride = null;
        delivery.Fail = false;
        var addCallsBefore = gateway.MemberAddCalls.Count;
        var second = await membership.TickAsync([], ct);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        gateway.MemberAddCalls.Should().HaveCount(addCallsBefore + 1);
        var freshName = gateway.MemberAddCalls[^1].Name!;
        freshName.Should().NotBe(firstName, "имя не переиспользуется (текущий реестр used + tombstone)");
        EtcdNodeName.TryParse(freshName, out var freshParts).Should().BeTrue();
        gateway.MemberAddCalls[^1].PeerUrls.Should().ContainSingle().Which.Should().Be($"http://{freshName}:2380");
        gateway.Store[EtcdDomainKeys.StateKey(freshParts.NodeId.ToString("x16", CultureInfo.InvariantCulture))]
            .Should().Be($"\"{ManagedNodeStates.Running}\"");
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(freshName));
    }

    private void SetupDeadMember(
        RecordingGateway gateway, out ManagedMember member,
        Func<string, ulong, Result>? removeOverride = null)
    {
        gateway.LeaderId = 1;
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))] = $"\"{ManagedNodeStates.Running}\"";
        gateway.Store[EtcdDomainKeys.PlacedOnKey(NodeId(1))] = "\"local\"";
        gateway.SeedUsed(1);
        gateway.MemberRemoveOverride = removeOverride;
        member = new ManagedMember(Name(1), NodeId(1), 1, Managed(1, 2));
    }

    [Fact]
    public async Task Remove_MemberNotFound_StillRemovesContainerVolumesAndKeepsTombstone()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        var driver = new RunningDriver();
        SetupDeadMember(gateway, out var member,
            (_, _) => Result.Failed(new EtcdHttpException(LeaderUrl, 400, "etcdserver: member not found")));
        var membership = NewMembership(gateway, driver: driver);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var result = await membership.TickAsync([StoppedFact(member, now - 300)], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        driver.Removed.Should().ContainSingle().Which.Should().Be((Name(1), true));
        gateway.MemberRemoveCalls.Should().ContainSingle().Which.Should().Be((LeaderUrl, 2UL));
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Removing}\"");
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(Name(1)),
            "keepTombstone:true сохраняет все три ключа до успешного нового члена");
    }

    [Fact]
    public async Task Remove_MemberRemoveTransient_ReturnsFailedWithoutRemovingResources()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        var driver = new RunningDriver();
        SetupDeadMember(gateway, out var member,
            (_, _) => Result.Failed(new EtcdUnreachableException("leader unavailable")));
        var membership = NewMembership(gateway, driver: driver);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var result = await membership.TickAsync([StoppedFact(member, now - 300)], ct);

        result.IsSuccess.Should().BeFalse();
        driver.Removed.Should().BeEmpty("transient remove не трогает контейнер/тома");
        gateway.MemberRemoveCalls.Should().ContainSingle().Which.Should().Be((LeaderUrl, 2UL));
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Running}\"");
    }

    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task Remove_MemberRemoveTransientStatus_ReturnsFailedWithoutRemovingResources(int status)
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        var driver = new RunningDriver();
        SetupDeadMember(gateway, out var member,
            (_, _) => Result.Failed(new EtcdHttpException(LeaderUrl, status, "etcdserver: transient")));
        var membership = NewMembership(gateway, driver: driver);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var result = await membership.TickAsync([StoppedFact(member, now - 300)], ct);

        result.IsSuccess.Should().BeFalse();
        driver.Removed.Should().BeEmpty();
        gateway.MemberRemoveCalls.Should().ContainSingle().Which.Should().Be((LeaderUrl, 2UL));
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Running}\"");
    }

    [Fact]
    public async Task Remove_MemberRemovePermanent_ReturnsFailedWithoutRemovingResources()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        var driver = new RunningDriver();
        SetupDeadMember(gateway, out var member,
            (_, _) => Result.Failed(new EtcdHttpException(LeaderUrl, 403, "etcdserver: permission denied")));
        var membership = NewMembership(gateway, driver: driver);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var result = await membership.TickAsync([StoppedFact(member, now - 300)], ct);

        result.IsSuccess.Should().BeFalse();
        driver.Removed.Should().BeEmpty();
        gateway.MemberRemoveCalls.Should().ContainSingle().Which.Should().Be((LeaderUrl, 2UL));
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Running}\"");
        gateway.Store[EtcdDomainKeys.PlacedOnKey(NodeId(1))].Should().Be("\"local\"");
    }

    [Fact]
    public async Task Promote_MemberVanished_RollsBackToTombstone()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 1);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2, learner: true));
        var driver = new RunningDriver();
        var delivery = new RecordingDelivery
        {
            OnDeliver = () => gateway.Members.RemoveAll(m => m.Id == 2),
        };
        var membership = NewMembership(gateway, delivery, driver);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle().Which.Should().Be((LeaderUrl, 2UL));
        driver.Removed.Should().ContainSingle().Which.Should().Be((Name(1), true));
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Removing}\"");
        gateway.MemberAddCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Resume_ProvisioningVotingNonLeader_StoppedContainer_Replaced()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        SeedProvisioningLearner(gateway, leaderId: 1);
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2)); // voting, не лидер
        var driver = new RunningDriver
        {
            InspectOverride = _ => Result<EtcdNodeInspection?>.Success(new EtcdNodeInspection("local", Running: false)),
        };
        var membership = NewMembership(gateway, driver: driver);

        var first = await membership.TickAsync([], ct);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle().Which.Should().Be((LeaderUrl, 2UL));
        driver.Removed.Should().ContainSingle().Which.Should().Be((Name(1), true));
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Removing}\"");

        var second = await membership.TickAsync([], ct);

        second.IsSuccess.Should().BeTrue(second.Error?.Message);
        var added = gateway.MemberAddCalls.Should().ContainSingle().Subject;
        added.Name.Should().NotBe(Name(1), "полная замена даёт новое случайное имя");
        EtcdNodeName.TryParse(added.Name!, out var parts).Should().BeTrue();
        added.PeerUrls.Should().ContainSingle().Which.Should().Be($"http://{added.Name}:2380");
        gateway.Store[EtcdDomainKeys.StateKey(parts.NodeId.ToString("x16", CultureInfo.InvariantCulture))]
            .Should().Be($"\"{ManagedNodeStates.Running}\"");
        driver.Ensured.Should().OnlyContain(s => s.Name == added.Name, "EnsureNodeAsync для старого узла не вызывался");
    }

    private static string NodeCertJson()
        => ApiTlsJson.SerializeClient(new ApiTlsClientMaterial("cert", "key", 1, "etcdnode"));

    private static ApiTlsProcess NewApiTls(RecordingGateway gateway)
        => new(gateway, [Endpoint], () => new ServiceCatalog([], []),
            TimeProvider.System, NullLogger<ApiTlsProcess>.Instance);

    [Fact]
    public async Task AddAsync_IssuesNodeCertBeforeContainerAndBlocksOnIssueFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        // Валидный JSON с реальной парой CA из TestPki.GenerateCa: fail-closed чтение
        // /workers/api_tls/etcdnode в A5 проходит (l-etcdnode-server-cert.md §3).
        var ca = TestPki.GenerateCa("api-tls");
        var (commonCert, commonKey) = TestPki.IssueCertificate(ca.CaPem, ca.CaKeyPem, "etcdnode");
        gateway.Store[EtcdDomainKeys.CertKey] = ApiTlsJson.SerializeServer(
            new ApiTlsServerMaterial(commonCert, commonKey, ca.CaPem, ca.CaKeyPem, 1, "it"));
        var driver = new RunningDriver();
        var membership = NewMembership(gateway, driver: driver, apiTls: NewApiTls(gateway));

        var first = await membership.TickAsync([], ct);

        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        var addedName = gateway.MemberAddCalls.Should().ContainSingle().Subject.Name!;
        var nodeCertKey = NodeCertPrefix + addedName;
        // Явный ассерт индексов: запись ключа серта узла раньше EnsureNodeAsync (A5).
        gateway.Operations.IndexOf($"{nodeCertKey} put").Should().BeLessThan(
            gateway.Operations.IndexOf("EnsureNodeAsync"),
            "выпуск ключа серта узла предшествует созданию контейнера (a-membership.md A5)");
        gateway.Operations.IndexOf($"{nodeCertKey} put").Should().BeGreaterThanOrEqualTo(0);
        gateway.Operations.IndexOf("EnsureNodeAsync").Should().BeGreaterThanOrEqualTo(0);
        var spec = driver.Ensured.Should().ContainSingle().Subject;
        var envCertPem = spec.Env.Should().ContainKey("ETCDNODE_API_TLS_CERT").WhoseValue;
        var envKeyPem = spec.Env.Should().ContainKey("ETCDNODE_API_TLS_KEY").WhoseValue;
        spec.Env["ETCDNODE_API_TLS_CLIENT_CA"].Should().Be(ca.CaPem,
            "общий корневой CA из /workers/api_tls/etcdnode");
        spec.Env.Should().NotContainKey("ETCDNODE_API_TLS_CLIENT_CA_KEY",
            "закрытый ключ общего CA в env не передаётся");
        spec.Env["ETCDNODE_API_TLS_CLIENT_CERT"].Should().Be("client-cert");
        spec.Env["ETCDNODE_API_TLS_CLIENT_KEY"].Should().Be("client-key");
        var validNodeCert = gateway.Store[nodeCertKey];
        var nodeCertMaterial = ApiTlsJson.ParseClient(validNodeCert)!;
        // Через env передаётся ТОЛЬКО временный серт на <expected name> для
        // POST /api/etcd/password; постоянный серт узла и общий серверный серт
        // в env не попадают (00-etcd-contract.md §1, l-etcdnode-server-cert.md §3).
        envCertPem.Should().NotBe(nodeCertMaterial.CertPem);
        envKeyPem.Should().NotBe(nodeCertMaterial.KeyPem);
        envCertPem.Should().NotBe(commonCert);
        envKeyPem.Should().NotBe(commonKey);
        using var tempCert = X509Certificate2.CreateFromPem(envCertPem, envKeyPem);
        using var caCert = X509Certificate2.CreateFromPem(ca.CaPem);
        tempCert.HasPrivateKey.Should().BeTrue();
        tempCert.Subject.Should().Be($"CN={addedName}", "CN = <expected name>");
        tempCert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single()
            .EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value)
            .Should().ContainSingle().Which.Should().Be("1.3.6.1.5.5.7.3.1", "EKU serverAuth");
        var san = tempCert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        san.EnumerateDnsNames().Should().ContainSingle().Which.Should().Be(addedName,
            "SAN только <name>");
        san.EnumerateIPAddresses().Should().BeEmpty();
        var notBefore = new DateTimeOffset(tempCert.NotBefore.ToUniversalTime());
        var notAfter = new DateTimeOffset(tempCert.NotAfter.ToUniversalTime());
        (notAfter - notBefore).Should().Be(TimeSpan.FromMinutes(5), "срок действия 5 минут");
        ApiTlsValidator.IsServer(tempCert, caCert, [addedName], [], DateTimeOffset.UtcNow)
            .Should().BeTrue("подпись общим корневым CA из /workers/api_tls/etcdnode");
        gateway.Store.Keys.Where(k => k.StartsWith(NodeCertPrefix, StringComparison.Ordinal))
            .Should().ContainSingle().Which.Should().Be(nodeCertKey,
                "временный серт в etcd не записывается");
        gateway.Store.Values.Should().NotContain(envCertPem, "временный серт в etcd не записывается");
        gateway.Operations.Where(op => op.StartsWith(NodeCertPrefix, StringComparison.Ordinal))
            .Should().ContainSingle().Which.Should().Be($"{nodeCertKey} put");
        gateway.StatusEndpoints.Should().NotContain(
            e => e.Contains("/healthz", StringComparison.Ordinal),
            "до promote и чтения постоянного серта /healthz не требуется");

        // Повторный тик после успешной записи не переписывает валидный ключ.
        var repeat = await membership.TickAsync([], ct);

        repeat.IsSuccess.Should().BeTrue(repeat.Error?.Message);
        gateway.Store[nodeCertKey].Should().Be(validNodeCert, "валидный ключ не переписывается");

        // ISSUE_FAILED: отказ записи ключа серта блокирует создание контейнера.
        var failedGateway = new RecordingGateway { LeaderId = 1 };
        failedGateway.Members.Add(ExternalSeed());
        failedGateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        failedGateway.Store[EtcdDomainKeys.CertKey] = gateway.Store[EtcdDomainKeys.CertKey];
        failedGateway.FailCertPut = true;
        var failedDriver = new RunningDriver();
        var failedMembership = NewMembership(failedGateway, driver: failedDriver, apiTls: NewApiTls(failedGateway));

        var blocked = await failedMembership.TickAsync([], ct);

        blocked.IsSuccess.Should().BeFalse("ISSUE_FAILED блокирует создание контейнера");
        failedDriver.Ensured.Should().BeEmpty();
        failedGateway.Operations.Should().NotContain("EnsureNodeAsync");
        var failedName = failedGateway.MemberAddCalls.Should().ContainSingle().Subject.Name!;
        failedGateway.Operations.Should().Contain($"{NodeCertPrefix}{failedName} put",
            "ISSUE_FAILED — отказ записи ключа серта узла");
        failedGateway.Store.Should().NotContainKey(NodeCertPrefix + failedName);
    }

    [Fact]
    public async Task RemoveAsync_KeepTombstoneFalse_DeletesNodeCertWithNodeKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        // Второй external — кворум-гвард remove (после вывода останется ≥ 3 членов).
        gateway.Members.Add(new EtcdMember(4, "etcd2", ["http://etcd2:2380"], ["http://etcd2:2379"], false));
        gateway.Members.Add(Managed(1, 2));
        gateway.Members.Add(Managed(2, 3));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var nodeCertKey = NodeCertPrefix + Name(1);
        gateway.Store[nodeCertKey] = NodeCertJson();
        var membership = NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.StateKey(NodeId(1)));
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(1)));
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.UsedNameKey(Name(1)));
        gateway.Store.Should().NotContainKey(nodeCertKey);
        gateway.StatusEndpoints.Should().NotContain(
            e => e.Contains("/healthz", StringComparison.Ordinal),
            "RemoveAsync не требует /healthz 200 до promote");
    }

    [Fact]
    public async Task RemoveAsync_KeepTombstoneTrue_KeepsNodeCert()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway();
        var driver = new RunningDriver();
        SetupDeadMember(gateway, out var member,
            (_, _) => Result.Failed(new EtcdHttpException(LeaderUrl, 400, "etcdserver: member not found")));
        var nodeCertKey = NodeCertPrefix + Name(1);
        gateway.Store[nodeCertKey] = NodeCertJson();
        var membership = NewMembership(gateway, driver: driver);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var result = await membership.TickAsync([StoppedFact(member, now - 300)], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store[EtcdDomainKeys.StateKey(NodeId(1))].Should().Be($"\"{ManagedNodeStates.Removing}\"");
        gateway.Store.Should().ContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(1)));
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(Name(1)));
        gateway.Store.Should().ContainKey(nodeCertKey,
            "tombstone REMOVING сохраняет серт узла вместе с ключами ноды (keepTombstone:true)");
        gateway.StatusEndpoints.Should().NotContain(
            e => e.Contains("/healthz", StringComparison.Ordinal),
            "RemoveAsync не требует /healthz 200 до promote");
    }

    [Fact]
    public async Task CleanupOrphanKeysAsync_DeletesNodeCertForOrphanNode()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new RecordingGateway { LeaderId = 1 };
        gateway.Members.Add(ExternalSeed());
        gateway.Members.Add(Managed(1, 2));
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        // Осиротевший <n> без члена и без running-объекта: ключи ноды и серт удаляются;
        // running-объект защищает ключи и серт другого узла (A6).
        foreach (var k in new[] { 4, 6 })
        {
            gateway.Store[EtcdDomainKeys.StateKey(NodeId(k))] = $"\"{ManagedNodeStates.Running}\"";
            gateway.Store[EtcdDomainKeys.PlacedOnKey(NodeId(k))] = "\"local\"";
            gateway.Store[EtcdDomainKeys.UsedNameKey(Name(k))] = NodeId(k);
            gateway.Store[NodeCertPrefix + Name(k)] = NodeCertJson();
        }
        var driver = new RunningDriver
        {
            RunningNodeIdsOverride = (_, _) => Result<IReadOnlyList<string>>.Success((IReadOnlyList<string>)[NodeId(6)]),
        };
        var membership = NewMembership(gateway, driver: driver);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.StateKey(NodeId(4)));
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(4)));
        gateway.Store.Should().NotContainKey(EtcdDomainKeys.UsedNameKey(Name(4)));
        gateway.Store.Should().NotContainKey(NodeCertPrefix + Name(4));
        gateway.Store.Should().ContainKey(EtcdDomainKeys.StateKey(NodeId(6)));
        gateway.Store.Should().ContainKey(EtcdDomainKeys.PlacedOnKey(NodeId(6)));
        gateway.Store.Should().ContainKey(EtcdDomainKeys.UsedNameKey(Name(6)));
        gateway.Store.Should().ContainKey(NodeCertPrefix + Name(6));
    }
}
