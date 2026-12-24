using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Api;

namespace DataCluster.AdminPanel.UnitTests;

public class AdminPanelApiParserTests
{
    [Fact]
    public void ParseKeys_DecodesBase64AndRevisions()
    {
        var body = """
            {"items":[
              {"key":"/etcd/config","value_b64":"0L/RgNC40LLQtdGCCi0tLS0tQkVHSU4gQ0VSVElGSUNBVEUtLS0tLQpNSUlCCi0tLS0tRU5EIENFUlRJRklDQVRFLS0tLS0K","mod_revision":12,"version":3},
              {"key":"/etcd/nodes/n1","value_b64":"bGluZTEKbGluZTI=","mod_revision":7}
            ]}
            """;

        var result = AdminPanelApiParser.ParseKeys(body);

        result.Should().NotBeNull();
        result!.Items.Should().HaveCount(2);
        result.Items[0].Should().Be(new PanelKey(
            "/etcd/config",
            "привет\n-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n",
            12,
            3));
        result.Items[1].Should().Be(new PanelKey("/etcd/nodes/n1", "line1\nline2", 7, 0));
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ParseKeys_ErrorItem_BecomesParseError()
    {
        var body = """{"items":[{"key":"/k","error":"value is not a JSON object; redaction required"}]}""";

        var result = AdminPanelApiParser.ParseKeys(body);

        result.Should().NotBeNull();
        result!.Items.Should().BeEmpty();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Key.Should().Be("/k");
        result.Errors[0].Reason.Should().Be(
            "redacted value unavailable: value is not a JSON object; redaction required");
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{}")]
    [InlineData("""{"items":{}}""")]
    [InlineData("""{"items":[{"key":"/k","value_b64":"!!!"}]}""")]
    [InlineData("""{"items":[{"key":"/k","error":"x","value_b64":"eA=="}]}""")]
    [InlineData("""{"items":[{"key":""}]}""")]
    [InlineData("")]
    public void ParseKeys_InvalidShapeOrBase64_ReturnsNull(string body)
    {
        AdminPanelApiParser.ParseKeys(body).Should().BeNull();
    }

    [Fact]
    public void ParseMembers_MapsHexUrlsAndLearner()
    {
        var body = """
            {"members":[
              {"id":"2a","name":"node-a","peer_urls":["https://a:2380"],"client_urls":["https://a:2379"],"is_learner":true},
              {"id":"000B","name":"","peer_urls":[],"client_urls":["https://b:2379"],"is_learner":false}
            ]}
            """;

        var result = AdminPanelApiParser.ParseMembers(body);

        result.Should().NotBeNull();
        result!.Should().HaveCount(2);
        result[0].Id.Should().Be(42);
        result[0].Name.Should().Be("node-a");
        result[0].PeerUrls.Should().Equal("https://a:2380");
        result[0].ClientUrls.Should().Equal("https://a:2379");
        result[0].IsLearner.Should().BeTrue();
        result[1].Id.Should().Be(11);
        result[1].Name.Should().BeNull();
        result[1].PeerUrls.Should().BeEmpty();
        result[1].ClientUrls.Should().Equal("https://b:2379");
        result[1].IsLearner.Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"members":[{"id":"zz","name":"n","peer_urls":[],"client_urls":[],"is_learner":false}]}""")]
    [InlineData("{}")]
    [InlineData("""{"members":[{"id":"2a","name":"n","peer_urls":[],"client_urls":[],"is_learner":"true"}]}""")]
    [InlineData("""{"members":[{"id":"2a","name":"n","peer_urls":[1],"client_urls":[],"is_learner":false}]}""")]
    [InlineData("{broken")]
    public void ParseMembers_InvalidHexOrShape_ReturnsNull(string body)
    {
        AdminPanelApiParser.ParseMembers(body).Should().BeNull();
    }

    [Fact]
    public void ParseAlarms_MapsTypes()
    {
        var body = """
            {"alarms":[
              {"member_id":"1","alarm":"NOSPACE"},
              {"member_id":"2a","alarm":"CORRUPT"},
              {"member_id":"000B","alarm":"NONE"}
            ]}
            """;

        var result = AdminPanelApiParser.ParseAlarms(body);

        result.Should().NotBeNull();
        result!.Should().HaveCount(3);
        result[0].MemberId.Should().Be(1);
        result[0].Type.Should().Be(PanelAlarmType.NoSpace);
        result[1].MemberId.Should().Be(42);
        result[1].Type.Should().Be(PanelAlarmType.Corrupt);
        result[2].MemberId.Should().Be(11);
        result[2].Type.Should().Be(PanelAlarmType.None);
    }

    [Theory]
    [InlineData("""{"alarms":[{"member_id":"1","alarm":"OTHER"}]}""")]
    [InlineData("""{"alarms":[{"member_id":"x","alarm":"NONE"}]}""")]
    [InlineData("{}")]
    public void ParseAlarms_UnknownTypeOrInvalidHex_ReturnsNull(string body)
    {
        AdminPanelApiParser.ParseAlarms(body).Should().BeNull();
    }

    [Fact]
    public void ParseMaintenance_MapsAllFields()
    {
        var body = """
            {"members":[
              {"id":"2a","endpoint":"https://a:2379","reachable":true,"version":"3.5.12","db_size":1024,"leader":true,"raft_term":5,"errors":[]},
              {"id":"000B","endpoint":"https://b:2379","reachable":false,"version":"","db_size":0,"leader":false,"raft_term":0,"errors":["status unavailable"]}
            ]}
            """;

        var result = AdminPanelApiParser.ParseMaintenance(body);

        result.Should().NotBeNull();
        result!.Should().HaveCount(2);
        result[0].Id.Should().Be(42);
        result[0].Endpoint.Should().Be("https://a:2379");
        result[0].Reachable.Should().BeTrue();
        result[0].Version.Should().Be("3.5.12");
        result[0].DbSizeBytes.Should().Be(1024L);
        result[0].Leader.Should().BeTrue();
        result[0].RaftTerm.Should().Be(5UL);
        result[0].Errors.Should().BeEmpty();
        result[1].Id.Should().Be(11);
        result[1].Endpoint.Should().Be("https://b:2379");
        result[1].Reachable.Should().BeFalse();
        result[1].Version.Should().Be("");
        result[1].DbSizeBytes.Should().Be(0L);
        result[1].Leader.Should().BeFalse();
        result[1].RaftTerm.Should().Be(0UL);
        result[1].Errors.Should().Equal("status unavailable");
    }

    [Theory]
    [InlineData("""{"members":[{"id":"zz","endpoint":"https://a:2379","reachable":true,"version":"v","db_size":0,"leader":true,"raft_term":1,"errors":[]}]}""")]
    [InlineData("""{"members":[{"id":"2a","endpoint":"https://a:2379","reachable":true,"version":"v","db_size":"1024","leader":true,"raft_term":1,"errors":[]}]}""")]
    [InlineData("""{"members":[{"id":"2a","endpoint":"https://a:2379","reachable":true,"version":"v","db_size":0,"leader":true,"raft_term":1}]}""")]
    [InlineData("""{"members":[{"id":"2a","endpoint":"https://a:2379","reachable":true,"version":"v","db_size":0,"leader":true,"raft_term":-1,"errors":[]}]}""")]
    [InlineData("""{"members":[{"id":"2a","endpoint":"https://a:2379","reachable":true,"version":"v","db_size":0,"leader":true,"raft_term":1.5,"errors":[]}]}""")]
    [InlineData("{bad")]
    public void ParseMaintenance_InvalidShapeOrTypes_ReturnsNull(string body)
    {
        AdminPanelApiParser.ParseMaintenance(body).Should().BeNull();
    }
}
