using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class PlacementResolverTests
{
    private static S3WorkerDockerOptions Options(params string[] hosts) => new()
    {
        Mode = "Plain",
        Hosts = hosts.Select(name => new S3WorkerDockerHost { Name = name, Endpoint = "unix:///var/run/docker.sock" }).ToList(),
    };

    private static PlacementResolver Resolver(
        S3WorkerDockerOptions options, params (string Host, FakeDockerEngine Engine)[] engines)
    {
        var gateway = new DockerNodeGateway(
            options, new FakeDockerFactory(engines), new FakeEnvComposer());
        return new PlacementResolver(options, gateway);
    }

    [Fact]
    public async Task Placement_SelectorConjunction()
    {
        var options = Options("alpha", "beta", "gamma");
        var resolver = Resolver(options,
            ("alpha", new FakeDockerEngine()),
            ("beta", new FakeDockerEngine()),
            ("gamma", new FakeDockerEngine()));

        var matched = await resolver.ResolveAsync(
            new PlacementSelector(DockerHost: "beta"), CancellationToken.None);
        matched.IsSuccess.Should().BeTrue(matched.Error?.Message);
        matched.Value.Should().Be("beta");

        // Конъюнкция атрибутов: swarm-атрибут не соответствует хосту Plain-контура.
        var incompatible = await resolver.ResolveAsync(
            new PlacementSelector(DockerHost: "beta", SwarmNode: "gamma"), CancellationToken.None);
        incompatible.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task Placement_ZeroCandidatesIsTransient()
    {
        var options = Options("alpha");
        var engine = new FakeDockerEngine();
        var resolver = Resolver(options, ("alpha", engine));

        var result = await resolver.ResolveAsync(
            new PlacementSelector(DockerHost: "missing"), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("no placement candidates");
        engine.BusyPortsCalls.Should().Be(0);
    }

    [Fact]
    public async Task Placement_LeastLoadedTieBreakOrdinal()
    {
        var options = Options("b", "a", "c");
        var engineA = new FakeDockerEngine { BusyPorts = new HashSet<(string, int)> { ("a", 9000), ("a", 9001) } };
        var engineB = new FakeDockerEngine { BusyPorts = new HashSet<(string, int)> { ("b", 9000), ("b", 9001) } };
        var engineC = new FakeDockerEngine { BusyPorts = new HashSet<(string, int)> { ("c", 9000), ("c", 9001), ("c", 9002) } };
        var resolver = Resolver(options,
            ("b", engineB), ("a", engineA), ("c", engineC));

        // При равной загруженности ("a" и "b" по 2) tie-break по имени Ordinal → "a".
        var tie = await resolver.ResolveAsync(null, CancellationToken.None);
        tie.IsSuccess.Should().BeTrue(tie.Error?.Message);
        tie.Value.Should().Be("a");

        // Менее загруженный "b" выигрывает у "a" (3 против 2 → добавляем порт "a").
        engineA.BusyPorts.Add(("a", 9002));
        var least = await resolver.ResolveAsync(null, CancellationToken.None);
        least.IsSuccess.Should().BeTrue(least.Error?.Message);
        least.Value.Should().Be("b");
        engineA.BusyPortsCalls.Should().BeGreaterThan(0);
    }
}
