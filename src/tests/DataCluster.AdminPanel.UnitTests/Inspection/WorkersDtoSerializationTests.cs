using System.Text.Json;
using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

public class WorkersDtoSerializationTests
{
    [Fact]
    public void SerializedDtos_DoNotLeakPemOrPrivateFields()
    {
        var snapshot = TestSnapshots.Healthy(DateTimeOffset.UtcNow) with
        {
            WorkerEndpoints =
            [
                new WorkerEndpoint("etcd-node-00a3-1", "https://n1:8080", 1, "old"),
            ],
            WorkerCerts =
            [
                new WorkerCertEntry("etcdnode",
                    new WorkerApiCert("aa", "CN=etcdnode", "CN=ca", ["etcdnode"],
                        DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), 1, "etcdnode")),
                new WorkerCertEntry("etcd-node-00a3-1",
                    new WorkerApiCert("aa", "CN=etcd-node-00a3-1", "CN=ca", ["etcd-node-00a3-1"],
                        DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), 1, "etcdnode")),
            ],
            ServerClientCaPem = "-----BEGIN CERTIFICATE-----\nsecret\n-----END CERTIFICATE-----",
        };
        var workers = JsonSerializer.Serialize(
            WorkersMapper.Map(snapshot, [new CertCheck("etcdnode", true, null, true, false)]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var overview = JsonSerializer.Serialize(
            OverviewMapper.Map(snapshot, DateTimeOffset.UtcNow, 3),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        foreach (var json in new[] { workers, overview })
        {
            json.Should().NotContain("key_pem");
            json.Should().NotContain("client_ca_key_pem");
            json.Should().NotContain("ServerClientCaPem");
            json.Should().NotContain("OwnClientKeyPem");
            json.Should().NotContain("BEGIN CERTIFICATE");
        }

        workers.Should().Contain("\"cert-error\"");
        workers.Should().Contain("\"targetCertThumbprint\"");
    }
}
