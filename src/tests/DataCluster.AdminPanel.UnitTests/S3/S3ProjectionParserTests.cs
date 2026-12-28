using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests.S3;

/// <summary>
/// Тесты толерантного разбора проекции /s3/clusters/** (arch/adminpanel/processes/p-s3-domain-projection.md).
/// </summary>
public class S3ProjectionParserTests
{
    private static PanelKey Key(string suffix, string value) =>
        new("/s3/clusters/backups/" + suffix, value);

    [Fact]
    public void Config_WithoutStateIsActive()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":3,"etcd_backup":true,"created_unix":1760156800}"""),
        ]);

        result.Errors.Should().BeEmpty();
        var cluster = result.Clusters.Should().ContainSingle().Subject;
        cluster.Name.Should().Be("backups");
        cluster.State.Should().Be("ACTIVE");
        cluster.Platform.Should().Be("owns3");
        cluster.NodesDeclared.Should().Be(3);
        cluster.EtcdBackup.Should().BeTrue();
        cluster.CreatedUnix.Should().Be(1760156800);
    }

    [Fact]
    public void Config_NonInitializedAndToRemove()
    {
        var result = S3ProjectionParser.Parse(
        [
            new PanelKey("/s3/clusters/alpha/config", """{"platform":"owns3","nodes":1,"created_unix":100,"state":"NOT_INITIALIZED"}"""),
            new PanelKey("/s3/clusters/beta/config", """{"platform":"owns3","nodes":2,"created_unix":200,"state":"TO_REMOVE"}"""),
        ]);

        result.Clusters.Should().HaveCount(2);
        result.Clusters.Single(c => c.Name == "alpha").State.Should().Be("NOT_INITIALIZED");
        result.Clusters.Single(c => c.Name == "beta").State.Should().Be("TO_REMOVE");
    }

    [Fact]
    public void Nodes_ReadStateResourcesUsageAndPlacement()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":2,"created_unix":100}"""),
            Key("nodes/east1/state", "RUNNING"),
            Key("nodes/east1/placed_on", "h1"),
            Key("nodes/east1/placement", """{"docker_host":"h1"}"""),
            Key("nodes/east1/resources", """{"cpu":"2","mem":"4Gi","disk":"200Gi"}"""),
            Key("nodes/east1/usage", """{"used_bytes":100,"total_bytes":200,"updated_unix":1760156900}"""),
            Key("nodes/west1/state", "PROVISIONING"),
            Key("nodes/west1/placement", """{"swarm_node":"n1","swarm_labels":{"geo":"dc1"}}"""),
        ]);

        result.Errors.Should().BeEmpty();
        var east = result.Clusters.Single().Nodes.Single(n => n.Name == "east1");
        east.State.Should().Be("RUNNING");
        east.PlacedOn.Should().Be("h1");
        east.Placement!.DockerHost.Should().Be("h1");
        east.Resources!.Cpu.Should().Be("2");
        east.Resources.Mem.Should().Be("4Gi");
        east.Resources.Disk.Should().Be("200Gi");
        east.Usage!.UsedBytes.Should().Be(100);
        east.Usage.TotalBytes.Should().Be(200);
        east.Usage.UpdatedUnix.Should().Be(1760156900);
        east.Denied.Should().BeFalse();

        var west = result.Clusters.Single().Nodes.Single(n => n.Name == "west1");
        west.State.Should().Be("PROVISIONING");
        west.Placement!.SwarmNode.Should().Be("n1");
        west.Placement.SwarmLabels!["geo"].Should().Be("dc1");
    }

    [Fact]
    public void Endpoints_AndLinksAndDenylist()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":2,"created_unix":100}"""),
            Key("endpoints", "s3w-backups-east1:9000,s3w-backups-west1:9000"),
            Key("links", """[{"a":"east1","b":"west1"}]"""),
            Key("denylist", """["west1"]"""),
            Key("nodes/east1/state", "RUNNING"),
            Key("nodes/west1/state", "RUNNING"),
        ]);

        var cluster = result.Clusters.Single();
        cluster.Endpoints.Should().Be("s3w-backups-east1:9000,s3w-backups-west1:9000");
        cluster.Links.Should().ContainSingle().Which.Should().Be(new S3ReplicationLink("east1", "west1"));
        cluster.Denylist.Should().Equal("west1");
        cluster.Nodes.Single(n => n.Name == "west1").Denied.Should().BeTrue();
        cluster.Nodes.Single(n => n.Name == "east1").Denied.Should().BeFalse();
    }

    [Fact]
    public void ConnectivityAndSync_ReadStatesAndMatrices()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":2,"created_unix":100}"""),
            Key("connectivity", """{"state":"DEGRADED","checked_unix":1760156900,"links":{"east1":{"west1":"offline"}},"probe_error":"timeout"}"""),
            Key("sync", """{"state":"LAGGING","checked_unix":1760156901,"pairs":[{"from":"east1","to":"west1","missing":3,"extra":1,"lag_bytes":42,"lag_objects":3}],"last_error":"slow"}"""),
        ]);

        var cluster = result.Clusters.Single();
        cluster.Connectivity!.State.Should().Be("DEGRADED");
        cluster.Connectivity.CheckedUnix.Should().Be(1760156900);
        cluster.Connectivity.Links["east1"]["west1"].Should().Be("offline");
        cluster.Connectivity.ProbeError.Should().Be("timeout");
        cluster.Sync!.State.Should().Be("LAGGING");
        cluster.Sync.CheckedUnix.Should().Be(1760156901);
        cluster.Sync.Pairs.Should().ContainSingle().Which.Should().Be(
            new S3SyncPair("east1", "west1", 3, 1, 42, 3));
        cluster.Sync.LastError.Should().Be("slow");
    }

    [Fact]
    public void Secrets_ExposesOnlyRootUserAndKeyNamesPolicies()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":1,"created_unix":100}"""),
            Key("secrets", """{"root_user":"s3w-backups-root","root_password":"ROOT_SECRET_VALUE","access_keys":[{"name":"backups","access_key":"ACCESS_SECRET_VALUE","secret_key":"SECRET_SECRET_VALUE","policy":"read-write"},{"name":"panel","access_key":"PANEL_ACCESS_SECRET","secret_key":"PANEL_SECRET_VALUE","policy":"read-only"}]}"""),
        ]);

        var cluster = result.Clusters.Single();
        cluster.RootUser.Should().Be("s3w-backups-root");
        cluster.AccessKeys.Should().Equal(
            new S3AccessKeyMeta("backups", "read-write"),
            new S3AccessKeyMeta("panel", "read-only"));
        var serialized = System.Text.Json.JsonSerializer.Serialize(cluster);
        serialized.Should().NotContain("ROOT_SECRET_VALUE")
            .And.NotContain("ACCESS_SECRET_VALUE")
            .And.NotContain("SECRET_SECRET_VALUE")
            .And.NotContain("PANEL_ACCESS_SECRET")
            .And.NotContain("PANEL_SECRET_VALUE");
    }

    [Fact]
    public void PkiKeys_Ignored()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":1,"created_unix":100}"""),
            Key("pki/ca", """{"name":"backups","publicKeyPem":"PUB","private_key_pem":"CA_PRIVATE_SECRET"}"""),
            Key("pki/orchestrator", """{"certificate":"CERT","private_key_pem":"ORCH_PRIVATE_SECRET"}"""),
            Key("nodes/east1/pki", """{"certificate":"CERT","private_key_pem":"NODE_PRIVATE_SECRET"}"""),
        ]);

        result.Errors.Should().BeEmpty();
        result.UnknownKeys.Should().Be(0);
        var serialized = System.Text.Json.JsonSerializer.Serialize(result);
        serialized.Should().NotContain("CA_PRIVATE_SECRET")
            .And.NotContain("ORCH_PRIVATE_SECRET")
            .And.NotContain("NODE_PRIVATE_SECRET");
    }

    [Fact]
    public void UnknownKeysAndFields_IncrementUnknownKeys()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":1,"created_unix":100,"future_field":true}"""),
            Key("future_key", "value"),
            Key("nodes/east1/future_node_key", "value"),
        ]);

        result.Errors.Should().BeEmpty();
        result.UnknownKeys.Should().Be(3);
        result.Clusters.Single().UnknownKeys.Should().Be(3);
        result.Clusters.Single().State.Should().Be("ACTIVE");
    }

    [Fact]
    public void BrokenJson_ProducesParseErrorWithoutThrow()
    {
        var result = S3ProjectionParser.Parse(
        [
            Key("config", """{"platform":"owns3","nodes":1"""),
            Key("links", "not-json"),
        ]);

        result.Errors.Should().HaveCount(2);
        result.Errors.Select(e => e.Key).Should().BeEquivalentTo(
            "/s3/clusters/backups/config", "/s3/clusters/backups/links");
        result.Errors.Should().OnlyContain(e => !string.IsNullOrWhiteSpace(e.Reason));
    }

    [Fact]
    public void EmptyItems_EmptyResult()
    {
        var result = S3ProjectionParser.Parse([]);

        result.Clusters.Should().BeEmpty();
        result.Errors.Should().BeEmpty();
        result.UnknownKeys.Should().Be(0);
    }
}
