using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkerEndpointsParserTests
{
    [Fact]
    public void ParsesValidAndMalformed()
    {
        var kvs = new List<Kv>
        {
            new("/etcd/api/etcd-node-1", """{"url":"https://etcd-node-1:8080","instance":"etcd-node-1","since_unix":1756000000}""", 1),
            new("/etcd/api/bad", "{not-json", 2),
        };

        var parsed = WorkerEndpointsParser.Parse(kvs);

        parsed.Endpoints.Should().ContainSingle().Which
            .Should().Be(new WorkerEndpoint("etcd-node-1", "https://etcd-node-1:8080", 1756000000));
        parsed.Errors.Should().ContainSingle(e => e.Key == "/etcd/api/bad");
    }

    [Fact]
    public void MissingUrl_IsParseError()
    {
        var parsed = WorkerEndpointsParser.Parse(
            [new Kv("/etcd/api/x", """{"instance":"x"}""", 1)]);

        parsed.Endpoints.Should().BeEmpty();
        parsed.Errors.Should().ContainSingle();
    }

    [Fact]
    public void InvalidUrl_IsParseError()
    {
        var parsed = WorkerEndpointsParser.Parse(
        [
            new Kv("/etcd/api/relative", """{"url":"/api","since_unix":1}""", 1),
            new Kv("/etcd/api/scheme", """{"url":"ftp://host:21","since_unix":2}""", 2),
            new Kv("/etcd/api/http", """{"url":"http://host:8080","since_unix":3}""", 3),
        ]);

        parsed.Endpoints.Should().BeEmpty();
        parsed.Errors.Should().HaveCount(3);
    }

    [Fact]
    public void CertThumbprint_IsOptional()
    {
        var parsed = WorkerEndpointsParser.Parse(
        [
            new Kv("/etcd/api/new", """{"url":"https://new:8080","since_unix":1,"cert_thumbprint":"ab"}""", 1),
            new Kv("/etcd/api/old", """{"url":"https://old:8080","since_unix":2}""", 2),
        ]);

        parsed.Endpoints.Should().Contain(e => e.InstanceId == "new" && e.CertThumbprint == "ab");
        parsed.Endpoints.Should().Contain(e => e.InstanceId == "old" && e.CertThumbprint == null);
    }
}
