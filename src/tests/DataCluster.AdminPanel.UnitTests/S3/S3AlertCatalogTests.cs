using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Core.Alerting;
using DataCluster.AdminPanel.Core.Alerting.Rules;

namespace DataCluster.AdminPanel.UnitTests.S3;

/// <summary>Проверка полноты каталога алертов S3-домена и канала 2 по канону.</summary>
public class S3AlertCatalogTests
{
    internal static IReadOnlyList<IAlertRule> S3Rules =>
    [
        new S3ClusterNotInitializedRule(),
        new S3ClusterToRemoveRule(),
        new S3NodeNotRunningRule(),
        new S3EndpointsMissingRule(),
        new S3ConnectivityDegradedRule(),
        new S3ConnectivityDownRule(),
        new S3SyncLaggingRule(),
        new S3SyncDivergedRule(),
        new S3SyncStaleRule(),
        new S3NodeDiskUsageHighRule(),
        new S3NodesSameHostRule(),
        new S3NodeNotInMeshRule(),
        new S3KeyMalformedRule(),
    ];

    [Fact]
    public void Exact_ThirteenS3Kinds()
    {
        S3Rules.Should().HaveCount(13);
        S3Rules.Select(r => r.Kind).Should().OnlyHaveUniqueItems();

        string[] expected =
        [
            "s3-cluster-not-initialized",
            "s3-cluster-to-remove",
            "s3-node-not-running",
            "s3-endpoints-missing",
            "s3-connectivity-degraded",
            "s3-connectivity-down",
            "s3-sync-lagging",
            "s3-sync-diverged",
            "s3-sync-stale",
            "s3-node-disk-usage-high",
            "s3-nodes-same-host",
            "s3-node-not-in-mesh",
            "s3-key-malformed",
        ];
        S3Rules.Select(r => r.Kind).Should().BeEquivalentTo(expected);

        var canon = CanonAlertTable();
        canon.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Exact_OneS3WorkerChannel2Rule()
    {
        var rule = new S3WorkerApiUnreachableRule();
        var now = DateTimeOffset.UtcNow;
        var context = new AlertContext(null, now, 3);
        var knownEmpty = TestSnapshots.Healthy(now) with
        {
            S3WorkerAddressesKnown = true,
            S3WorkerActiveAddresses = [],
        };
        var unknown = TestSnapshots.Healthy(now) with
        {
            S3WorkerAddressesKnown = false,
            S3WorkerActiveAddresses = [],
        };

        var alerts = rule.Evaluate(knownEmpty, context).ToList();
        alerts.Should().ContainSingle();
        alerts[0].Id.Should().Be("worker-api-unreachable:s3worker");
        alerts[0].Kind.Should().Be("worker-api-unreachable");
        alerts[0].Target.Should().Be("s3worker");
        alerts[0].Severity.Should().Be(AlertSeverity.Critical);
        alerts[0].RemedyText.Should().NotBeNullOrWhiteSpace();

        rule.Evaluate(unknown, context).Should().BeEmpty();
    }

    private static IReadOnlyList<string> CanonAlertTable()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var path = Path.Combine(dir.FullName, "arch", "adminpanel", "processes", "q-s3-alerts.md");
            if (File.Exists(path))
            {
                return File.ReadAllLines(path)
                    .Where(line => line.StartsWith("| `s3-", StringComparison.Ordinal))
                    .Select(line => line.Split('`')[1])
                    .ToList();
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Канон arch/adminpanel/processes/q-s3-alerts.md не найден.");
    }
}
