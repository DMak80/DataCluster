// Спека seed-контейнера: без docker-политики перезапуска (spec §3.5,
// arch/etcdnode/06-node-supervision.md §5).
public class SeedSpecBuilderTests
{
    private static readonly TlsPackage Tls = new(
        "CA-PEM", "SERVER-CRT", "SERVER-KEY", "CLIENT-CRT", "CLIENT-KEY",
        "CA-KEY", "PANEL-CRT", "PANEL-KEY", "INTERNAL-CERT", "INTERNAL-KEY");
    private static readonly BootstrapTlsPackage Bootstrap = new(
        "BOOTSTRAP-CA", "BOOTSTRAP-CA-KEY", "TEMP-CLIENT-CERT", "TEMP-CLIENT-KEY");
    private static readonly StartupParameters Parameters =
        new() { Network = "dc-net", NodeCount = 5 };

    [Fact]
    public void SeedSpec_HasNoDockerRestartPolicy()
    {
        var convenient = SeedSpecBuilder.BuildSpec(Parameters, Tls, Bootstrap);
        convenient.RestartPolicy.Should().Be("no",
            "seed etcd-seed must not have a docker restart policy (06-node-supervision.md §5)");
        convenient.Ports.Should().Equal([new PortMap(8080, 0, "127.0.0.1")]);
        var env = SeedSpecBuilder.BuildEnv(Parameters, Tls, Bootstrap);
        var explicitSpec = SeedSpecBuilder.BuildSpec(Parameters, Tls, env);
        explicitSpec.RestartPolicy.Should().Be("no");
        explicitSpec.Ports.Should().Equal([new PortMap(8080, 0, "127.0.0.1")]);
    }
}
