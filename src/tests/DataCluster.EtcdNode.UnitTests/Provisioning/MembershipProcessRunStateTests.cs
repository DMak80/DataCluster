using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Каноническое условие перехода managed-узла в RUNNING
// (arch/etcdnode/processes/a-membership.md:144–146, ../01-agent.md §4,
// processes/l-etcdnode-server-cert.md §2 APPLIED) и бюджет ResumeAsync
// для booting-узла в пределах NodeBootSec.
public class MembershipProcessRunStateTests
{
    private const int Node = 1;

    private static readonly Lazy<(string CertPem, string Thumbprint)> Cert = new(() =>
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa("run-state-unit-ca");
        var (certPem, _) = TestPki.IssueCertificate(caPem, caKeyPem, SingleActionRig.Name(Node));
        return (certPem, ApiTlsValidator.Thumbprint(certPem));
    });

    private static string CertPem => Cert.Value.CertPem;
    private static string Thumb => Cert.Value.Thumbprint;

    [Fact]
    public async Task TickAsync_AfterPromote_WithoutCanonicalFacts_KeepsProvisioning()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, _, membership) = NewProvisioningRig();

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberPromoteCalls.Should().ContainSingle("promote выполнен, но серт агентом ещё не активирован");
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(Node))]
            .Should().Be($"\"{ManagedNodeStates.Provisioning}\"",
                "RUNNING не пишется до /etcd/instances/<name> и совпадения отпечатка /etcd/api/<name>");
        gateway.Store[EtcdWorkJournal.Key].Should().NotContain("\"phase\":\"done\"",
            "фаза done пишется только после канонического условия");
    }

    [Theory]
    [InlineData("canonical", true)]
    [InlineData("no-instances", false)]
    [InlineData("no-api", false)]
    [InlineData("bad-thumbprint", false)]
    [InlineData("no-cert", false)]
    [InlineData("broken-cert", false)]
    public async Task TickAsync_WritesRunning_OnlyWhenAllCanonicalFactsHold(string facts, bool expectedRunning)
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, _, membership) = NewProvisioningRig();
        var name = SingleActionRig.Name(Node);
        SeedCanonicalFacts(gateway, name, facts);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberPromoteCalls.Should().ContainSingle();
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(Node))]
            .Should().Be($"\"{(expectedRunning ? ManagedNodeStates.Running : ManagedNodeStates.Provisioning)}\"");
        if (expectedRunning)
        {
            gateway.Store[EtcdWorkJournal.Key].Should().Contain("\"phase\":\"done\"");
            membership.LastStructuralOp.Should().Be("promote");
        }
        else
        {
            gateway.Store[EtcdWorkJournal.Key].Should().NotContain("\"phase\":\"done\"");
        }
    }

    [Fact]
    public async Task ResumeAsync_BootingNode_NotReplacedWithinNodeBootBudget_ReplacedAfterExpiry()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, driver, membership) = NewProvisioningRig(voting: true, runningContainer: false);
        var stateKey = EtcdDomainKeys.StateKey(SingleActionRig.NodeId(Node));

        // Promoted, но ожидает активации постоянного серта; контейнер не running;
        // фаза promoting записана в пределах NodeBootSec — замены нет.
        gateway.Store[EtcdWorkJournal.Key] = Journal(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var within = await membership.TickAsync([], ct);

        within.IsSuccess.Should().BeTrue(within.Error?.Message);
        gateway.MemberRemoveCalls.Should().BeEmpty();
        driver.Removed.Should().BeEmpty();
        gateway.Store[stateKey].Should().Be($"\"{ManagedNodeStates.Provisioning}\"");

        // Бюджет истёк — A2 разрешает полную замену члена.
        gateway.Store[EtcdWorkJournal.Key] = Journal(
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() - SingleActionRig.Options().NodeBootSec - 1);
        var expired = await membership.TickAsync([], ct);

        expired.IsSuccess.Should().BeTrue(expired.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle()
            .Which.Should().Be((SingleActionRig.LeaderUrl, 2UL));
        driver.Removed.Should().ContainSingle()
            .Which.Should().Be((SingleActionRig.Name(Node), true));
        gateway.Store[stateKey].Should().Be($"\"{ManagedNodeStates.Removing}\"");
    }

    // N1: AddAsync не пишет «done» и не ставит LastStructuralOp="add", пока
    // не выполнено каноническое условие RUNNING (a-membership.md:144–146).
    [Fact]
    public async Task AddAsync_WithoutCanonicalFacts_DoesNotWriteDoneOrSetLastStructuralOp()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var membership = SingleActionRig.NewMembership(gateway);

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var addedName = gateway.MemberAddCalls.Should().ContainSingle().Subject.Name!;
        gateway.MemberPromoteCalls.Should().ContainSingle();
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeIdFromName(addedName))]
            .Should().Be($"\"{ManagedNodeStates.Provisioning}\"");
        gateway.Store[EtcdWorkJournal.Key].Should().NotContain("\"phase\":\"done\"",
            "фаза done наступает только после state=RUNNING");
        membership.LastStructuralOp.Should().NotBe("add",
            "операция add не завершена до канонического RUNNING (promote уже выполнен)");
    }

    // N2: ISSUE_FAILED — learner без контейнера заменяется на следующем тике,
    // без ожидания NodeBootSec (a-membership.md:114–117).
    [Fact]
    public async Task ResumeAsync_IssueFailedLearner_ReplacedImmediatelyWithinNodeBootBudget()
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, driver, membership) = NewProvisioningRig(voting: false, runningContainer: false);
        gateway.Store[EtcdWorkJournal.Key] = Journal("membership", "add-learner",
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle()
            .Which.Should().Be((SingleActionRig.LeaderUrl, 2UL));
        driver.Removed.Should().ContainSingle()
            .Which.Should().Be((SingleActionRig.Name(Node), true));
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(Node))]
            .Should().Be($"\"{ManagedNodeStates.Removing}\"");
    }

    // N3: посторонняя запись в общем /etcd/work не сбрасывает окно promoting.
    [Theory]
    [InlineData("cert-rotation", "start")]
    [InlineData("membership", "orphan-cleanup")]
    public async Task ResumeAsync_ForeignWorkJournalEntry_DoesNotResetBootBudget(string op, string phase)
    {
        var ct = TestContext.Current.CancellationToken;
        var (gateway, driver, membership) = NewProvisioningRig(voting: true, runningContainer: false);
        gateway.Store[EtcdWorkJournal.Key] = Journal(op, phase, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        var result = await membership.TickAsync([], ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        gateway.MemberRemoveCalls.Should().ContainSingle();
        driver.Removed.Should().ContainSingle();
        gateway.Store[EtcdDomainKeys.StateKey(SingleActionRig.NodeId(Node))]
            .Should().Be($"\"{ManagedNodeStates.Removing}\"");
    }

    private static (SingleActionEtcdGateway Gateway, SingleActionEtcdNodeDriver Driver, MembershipProcess Membership)
        NewProvisioningRig(bool voting = false, bool runningContainer = true)
    {
        var gateway = SingleActionRig.NewGateway();
        gateway.LeaderId = 1;
        gateway.Members.Add(SingleActionRig.ExternalSeed());
        gateway.Members.Add(SingleActionRig.Managed(Node, 2, learner: !voting));
        var nodeId = SingleActionRig.NodeId(Node);
        gateway.Store[EtcdDomainKeys.StateKey(nodeId)] = $"\"{ManagedNodeStates.Provisioning}\"";
        gateway.Store[EtcdDomainKeys.PlacedOnKey(nodeId)] = "\"local\"";
        gateway.Store[EtcdDomainKeys.ConfigKey] = EtcdConfigJson.Serialize(1, 1);
        var driver = new SingleActionEtcdNodeDriver();
        if (!runningContainer)
            driver.InspectOverride = _ => Result<EtcdNodeInspection?>.Success(
                new EtcdNodeInspection("local", Running: false));
        return (gateway, driver, SingleActionRig.NewMembership(gateway, driver));
    }

    private static void SeedCanonicalFacts(SingleActionEtcdGateway gateway, string name, string facts)
    {
        if (facts != "no-cert")
            gateway.Store[EtcdDomainKeys.NodeServerCertKey(name)] = ApiTlsJson.SerializeWorkerServer(
                new ApiTlsWorkerServerMaterial(
                    facts == "broken-cert" ? "{broken-pem" : CertPem, "unit-key", 1, "etcdnode"));
        if (facts != "no-instances")
            gateway.Store[EtcdDomainKeys.InstancesPrefix + name] = $"\"{name}\"";
        if (facts != "no-api")
            gateway.Store[EtcdDomainKeys.ApiPrefix + name] = ApiJson(
                name, facts == "bad-thumbprint" ? "0000deadbeef" : Thumb);
    }

    private static string ApiJson(string name, string thumbprint)
        => $$"""{"url":"https://{{name}}:8080","instance":"{{name}}","since_unix":1,"cert_thumbprint":"{{thumbprint}}"}""";

    private static string Journal(long updatedUnix)
        => Journal("membership", "promoting", updatedUnix);

    private static string Journal(string op, string phase, long updatedUnix)
        => $"{{\"op\":\"{op}\",\"phase\":\"{phase}\",\"updated_unix\":{updatedUnix},\"instance\":\"unit-rig\"}}";
}
