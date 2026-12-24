// Спека seed-контейнера: без docker-политики перезапуска (spec §3.5,
// arch/etcdnode/06-node-supervision.md §5).
public class SeedSpecBuilderTests
{
    private static readonly TlsPackage Tls = new(
        "CA-PEM", "SERVER-CRT", "SERVER-KEY", "CLIENT-CRT", "CLIENT-KEY",
        "CA-KEY", "PANEL-CRT", "PANEL-KEY");
    private static readonly StartupParameters Parameters =
        new() { Network = "dc-net", NodeCount = 5 };

    [Fact]
    public void SeedSpec_HasNoDockerRestartPolicy()
    {
        SeedSpecBuilder.BuildSpec(Parameters, Tls).RestartPolicy.Should().Be("no",
            "seed etcd-seed must not have a docker restart policy (06-node-supervision.md §5)");
        var env = SeedSpecBuilder.BuildEnv(Parameters, Tls);
        SeedSpecBuilder.BuildSpec(Parameters, Tls, env).RestartPolicy.Should().Be("no");
    }
}
