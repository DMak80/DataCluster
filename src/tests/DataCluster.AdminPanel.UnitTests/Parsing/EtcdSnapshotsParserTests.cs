using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class EtcdSnapshotsParserTests
{
    [Fact]
    public void ParsesFullKey()
    {
        var kv = new Kv("/etcd/snapshots",
            """{"state":"OK","last_uploaded_unix":1759330000,"last_object":"etcd/x","last_sha256":"abc","size_bytes":2048,"interval_min":60}""", 1);

        var (info, errors) = EtcdSnapshotsParser.Parse(kv);

        errors.Should().BeEmpty();
        info!.State.Should().Be("OK");
        info.LastUploadedUnix.Should().Be(1759330000);
        info.IntervalMin.Should().Be(60);
    }

    [Fact]
    public void FailedCarriesError()
    {
        var (info, errors) = EtcdSnapshotsParser.Parse(
            new Kv("/etcd/snapshots", """{"state":"FAILED","error":"S3 unavailable"}""", 1));

        errors.Should().BeEmpty();
        info!.State.Should().Be("FAILED");
        info.Error.Should().Be("S3 unavailable");
    }

    [Fact]
    public void BrokenJson_IsParseError_NullInfo()
    {
        var (info, errors) = EtcdSnapshotsParser.Parse(new Kv("/etcd/snapshots", "{not-json", 1));

        info.Should().BeNull();
        errors.Should().ContainSingle(e => e.Key == "/etcd/snapshots");
    }

    [Fact]
    public void MissingKey_IsNullWithoutErrors()
    {
        var (info, errors) = EtcdSnapshotsParser.Parse(null);

        info.Should().BeNull();
        errors.Should().BeEmpty();
    }
}
