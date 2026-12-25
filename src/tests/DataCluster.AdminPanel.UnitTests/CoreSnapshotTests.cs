using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

/// <summary>Базовые инварианты модели снапшота и фабрика тестовых состояний.</summary>
public class CoreSnapshotTests
{
    [Fact]
    public void Snapshot_IsImmutableRecord_WithCanonicalFields()
    {
        var snapshot = TestSnapshots.Healthy(DateTimeOffset.UnixEpoch);

        snapshot.Domain.Should().NotBeNull();
        snapshot.WorkerCerts.Should().BeEmpty();
        snapshot.ApiClientServices.Should().BeEmpty();
        snapshot.ServerClientCaPem.Should().BeNull();
        snapshot.Alerts.Should().BeEmpty();
        snapshot.ParseErrors.Should().BeEmpty();
    }

    [Fact]
    public void PasswordHash_UsesCanonicalSha256Prefix()
    {
        var hash = PasswordHasher.Compute("secret", "net");

        hash.Should().StartWith("$sha256$");
        hash.Should().HaveLength("$sha256$".Length + 64);
        PasswordHasher.IsCanonical(hash).Should().BeTrue();
        PasswordHasher.IsCanonical("$sha256$XYZ").Should().BeFalse();
    }
}

internal static class TestSnapshots
{
    public static EtcdSnapshot Healthy(DateTimeOffset builtAt)
        => new(
            builtAt,
            HealthyEtcd(builtAt),
            new EtcdDomainInfo(3, 1759330000,
            [
                new ManagedNodeView("7f3c9a21b4e60d581", "RUNNING", "local"),
                new ManagedNodeView("7f3c9a21b4e60d582", "RUNNING", "local"),
                new ManagedNodeView("7f3c9a21b4e60d583", "RUNNING", "local"),
            ]),
            new EtcdSnapshotExportInfo("OK", 1759330000, "obj", "sha", 10, 60, null),
            [],
            [],
            null,
            [],
            [],
            [],
            []);

    public static EtcdStatus HealthyEtcd(
        DateTimeOffset at, int alive = 1, int total = 1, ulong leader = 42)
        => new(
            true,
            [.. Enumerable.Range(0, total).Select(i => new EtcdEndpoint(
                $"http://etcd{i + 1}:2379",
                i < alive,
                1.0,
                "3.5.21",
                1024,
                i < alive ? leader : null,
                1,
                1,
                i < alive ? [] : ["connection refused"]))],
            [new PanelMember(leader, "etcd1", ["http://peer"], ["http://client"])],
            [],
            "http://etcd1:2379",
            false,
            at,
            0);
}

internal sealed class FixedTimeProvider : TimeProvider
{
    public DateTimeOffset Utc { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Utc;
}
