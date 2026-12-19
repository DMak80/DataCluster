using System.Text.Json;
using DataCluster.AdminPanel.Api.Certs;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Parsing;
using DataCluster.AdminPanel.Etcd.Settings;
using DataCluster.Shared.Etcd.Client;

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
        IReadOnlyList<WorkerCertEntry> certs, string caPem, PanelSettingsSnapshot? settings = null)
    {
        var store = new SettableStore
        {
            Current = TestSnapshots.Healthy(DateTimeOffset.UtcNow) with
            {
                WorkerCerts = certs,
                ApiClientServices = ["adminpanel"],
                ServerClientCaPem = caPem,
            },
        };
        var panel = new PanelSettingsStore();
        if (settings is not null)
            panel.Replace(settings);
        return new CertificateCheckService(store, panel, new FixedTimeProvider { Utc = DateTimeOffset.UtcNow });
    }

    private static PanelSettingsSnapshot OwnSettings(string certPem, string keyPem)
        => new("net", null, null, null, certPem, keyPem, 1);

    [Fact]
    public void ValidServerAndClient_AreGreen()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode", TestPki.ServerAuth);
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem, OwnSettings(clientPem, clientKey));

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
        var service = Make([Entry("etcdnode", serverPem, serverKey)], caPem);

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "adminpanel" && !c.Valid);
    }

    [Fact]
    public void NoEku_IsRed()
    {
        var (caPem, caKeyPem) = TestPki.GenerateCa();
        var (serverPem, serverKey) = TestPki.Issue(caPem, caKeyPem, "etcdnode");
        var (clientPem, clientKey) = TestPki.Issue(caPem, caKeyPem, "adminpanel", TestPki.ClientAuth);
        var service = Make(
            [Entry("etcdnode", serverPem, serverKey), Entry("adminpanel", clientPem, clientKey)],
            caPem, OwnSettings(clientPem, clientKey));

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
            caPem, OwnSettings(clientPem, clientKey));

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
            caPem, OwnSettings(clientPem, clientKey));

        var checks = service.Check();

        checks.Should().Contain(c => c.Name == "etcdnode" && !c.Valid);
    }
}
