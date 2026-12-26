using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Api;

namespace DataCluster.AdminPanel.UnitTests;

/// <summary>Проверка строгого парсера ответов канала 1 (arch/etcdnode/07-api.md §2).</summary>
public class WorkerManagementParserTests
{
    [Fact]
    public void ParseWorkers_ReadsAllFields_AndSortsByInstanceOrdinal()
    {
        var body = """
            {"items":[
              {"instance":"b","address":"https://s3worker-b:8080","status":"ACTIVE","leader":false,"last_seen_unix":10,"unknown":"ignored"},
              {"instance":"A","address":"https://s3worker-a:8080","status":"STALE","leader":true,"last_seen_unix":5,"extra":42}
            ]}
            """;

        var items = Channel1WorkerParser.ParseWorkers(body);

        items.Should().Equal(
            new WorkerAddressStatusItem("A", "https://s3worker-a:8080", WorkerAddressStatus.Stale, true, 5),
            new WorkerAddressStatusItem("b", "https://s3worker-b:8080", WorkerAddressStatus.Active, false, 10));
    }

    [Fact]
    public void ParseWorkers_AcceptsEmptyItems()
    {
        var items = Channel1WorkerParser.ParseWorkers("""{"items":[]}""");

        items.Should().BeEmpty();
    }

    [Fact]
    public void ParseWorkers_RejectsUnknownStatusAndNonHttpsAddress()
    {
        var unknownStatus = """{"items":[{"instance":"a","address":"https://s3worker-a:8080","status":"ALIVE","leader":false,"last_seen_unix":10}]}""";
        var nonHttpsAddress = """{"items":[{"instance":"a","address":"http://s3worker:8080","status":"ACTIVE","leader":false,"last_seen_unix":10}]}""";

        Assert.Throws<Channel1ResponseFormatException>(() => Channel1WorkerParser.ParseWorkers(unknownStatus));
        Assert.Throws<Channel1ResponseFormatException>(() => Channel1WorkerParser.ParseWorkers(nonHttpsAddress));
    }

    [Fact]
    public void ParseServerCert_GetWithEmptyItemsHasGeneratedTrue_AndOmitsUpdatedUnixWhenFalse()
    {
        var allProvided = Channel1WorkerParser.ParseServerCert(
            """{"type":"s3worker","generated":true,"items":[]}""");
        var missing = Channel1WorkerParser.ParseServerCert(
            """{"type":"s3worker","generated":false,"items":[{"instance":"i1","generated":false}]}""");

        allProvided.Type.Should().Be("s3worker");
        allProvided.Generated.Should().BeTrue();
        allProvided.Items.Should().BeEmpty();
        missing.Type.Should().Be("s3worker");
        missing.Generated.Should().BeFalse();
        missing.Items.Should().ContainSingle().Which.Should().Be(
            new WorkerServerCertItem("i1", false, null));
    }

    [Fact]
    public void ParseServerCert_RejectsGeneratedTrueWithoutUpdatedUnix()
    {
        var missing = """{"type":"s3worker","generated":true,"items":[{"instance":"i1","generated":true}]}""";
        var nullUnix = """{"type":"s3worker","generated":true,"items":[{"instance":"i1","generated":true,"updated_unix":null}]}""";

        Assert.Throws<Channel1ResponseFormatException>(() => Channel1WorkerParser.ParseServerCert(missing));
        Assert.Throws<Channel1ResponseFormatException>(() => Channel1WorkerParser.ParseServerCert(nullUnix));
    }

    [Fact]
    public void ParseCount_RejectsNegativeOrFractional()
    {
        Assert.Throws<Channel1ResponseFormatException>(() =>
            Channel1WorkerParser.ParseCount("""{"type":"s3worker","count":-1}"""));
        Assert.Throws<Channel1ResponseFormatException>(() =>
            Channel1WorkerParser.ParseCount("""{"type":"s3worker","count":1.5}"""));

        Channel1WorkerParser.ParseCount("""{"type":"s3worker","count":0}""")
            .Should().Be(new WorkerCountInfo("s3worker", 0));
    }
}
