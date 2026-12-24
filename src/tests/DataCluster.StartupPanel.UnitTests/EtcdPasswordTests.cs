// Пароль etcd оператора: пустой допускается PUT /api/startup, не влияет на
// хэш пароля панели (arch/startup-panel/02-api.md §2, 04-tls-zip.md §2).
public class EtcdPasswordTests
{
    [Fact]
    public void EtcdPassword_Default_IsEmpty_AndValidateAllowsIt()
    {
        var parameters = new StartupParameters();
        parameters.EtcdPassword.Should().BeEmpty();
        parameters.Validate().Should().BeNull("PUT /api/startup допускает пустой etcdPassword");
        new StartupParameters { EtcdPassword = "etcd-secret" }.Validate().Should().BeNull();
    }

    [Fact]
    public void EtcdPassword_DoesNotChangeAdminPanelPasswordHash()
    {
        var tls = new TlsPackage(
            "CA-PEM", "SERVER-CRT", "SERVER-KEY", "CLIENT-CRT", "CLIENT-KEY",
            "CA-KEY", "PANEL-CRT", "PANEL-KEY", "INTERNAL-CERT", "INTERNAL-KEY");
        var bootstrap = new BootstrapTlsPackage(
            "BOOTSTRAP-CA", "BOOTSTRAP-CA-KEY", "TEMP-CLIENT-CERT", "TEMP-CLIENT-KEY");
        var first = new StartupParameters { Network = "dc-net", Password = "secret", EtcdPassword = "etcd-a" };
        var second = new StartupParameters { Network = "dc-net", Password = "secret", EtcdPassword = "etcd-b" };
        var firstEnv = SeedSpecBuilder.BuildEnv(first, tls, bootstrap);
        var secondEnv = SeedSpecBuilder.BuildEnv(second, tls, bootstrap);

        firstEnv["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"]
            .Should().Be(PasswordHasher.Compute("secret", "dc-net"));
        secondEnv["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"]
            .Should().Be(firstEnv["ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH"]);
    }
}
