using System.Text.Json;
using DataCluster.AdminPanel.Api.Certs;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.UnitTests;

public class CertificateCheckServiceTests
{
    private sealed class SettableStore : ISnapshotStore
    {
        public EtcdSnapshot? Current { get; set; }
        public void Replace(EtcdSnapshot snapshot) => Current = snapshot;
    }

    private static WorkerCertEntry Entry(string name, string certPem, string keyPem, long updated = 1)
    {
        var json = JsonSerializer.Serialize(new
        {
            cert_pem = certPem,
            key_pem = keyPem,
            updated_unix = updated,
            updated_by = "etcdnode",
        });
        var parsed = WorkerCertParser.Parse($"/workers/api_tls/{name}", new Kv($"/workers/api_tls/{name}", json, 1));
        return new WorkerCertEntry(name, parsed.Cert!, parsed.RawData);
    }

    private static CertificateCheckService Make(
        IReadOnlyList<WorkerCertEntry> certs, string? caPem, string? ownCertPem = null, string? ownKeyPem = null)
    {
        var store = new SettableStore
        {
            Current = TestSnapshots.Healthy(DateTimeOffset.UtcNow) with
            {
                WorkerCerts = certs,
                ApiClientServices = ["adminpanel"],
            },
        };
        var material = new WorkerTlsMaterial(
            Options.Create(new ApiTlsOptions
            {
                ClientCert = ownCertPem,
                ClientKey = ownKeyPem,
                ClientCaPem = caPem,
            }),
            NullLogger<WorkerTlsMaterial>.Instance);
        return new CertificateCheckService(store, material, new FixedTimeProvider { Utc = DateTimeOffset.UtcNow });
    }

    [Fact]
    public void ValidServerAndClient_AreGreen()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem, clientPem, clientKey);

        var checks = service.Check();

        checks.Should().OnlyContain(c => c.Valid);
        checks.Should().Contain(c => c.Name == "etcdnode" && c.IsServer);
        checks.Should().Contain(c => c.Name == "adminpanel" && c.IsOwn);
    }

    [Fact]
    public void Missing_ClientCert_IsRed()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)], caPem);

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "adminpanel" && !c.Valid && c.Reason!.Contains("env"));
    }

    [Fact]
    public void MissingEnvCa_IsRed()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem: null, ownCertPem: clientPem, ownKeyPem: clientKey);

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "etcdnode" && !c.Valid);
        checks.Should().Contain(c => c.Name == "adminpanel" && !c.Valid);
        checks.Where(c => !c.Valid).Should().OnlyContain(c => c.Reason!.Contains("client CA"));
    }

    [Fact]
    public void NoEku_IsRed()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode");
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem, clientPem, clientKey);

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "etcdnode" && !c.Valid);
    }

    [Fact]
    public void WrongChain_IsRed()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (otherCa, otherKey) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        var (clientPem, clientKey) = TestPki.Issue(otherCa, otherKey, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem, clientPem, clientKey);

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "adminpanel" && !c.Valid);
    }

    [Fact]
    public void Expired_IsRed()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.SelfSigned("etcdnode", TestPki.ServerAuth,
            notBefore: DateTimeOffset.UtcNow.AddDays(-10), notAfter: DateTimeOffset.UtcNow.AddDays(-2));
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem, clientPem, clientKey);

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "etcdnode" && !c.Valid);
    }
}
