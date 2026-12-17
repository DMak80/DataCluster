using DataCluster.EtcdNode.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Локальный том слепков (arch/etcdnode/02-snapshots.md §2): слепком считается
// ТОЛЬКО файл под каноническим именем; прочие файлы по маске — сироты
// (вычищаются с WARN), уборка покрытых удаляет снятые не позже покрытия.
public sealed class SnapshotVolumeTests : IDisposable
{
    private const string Hash =
        "3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621";

    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), $"etcdnode-snapshots-{Guid.NewGuid():N}");

    public SnapshotVolumeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // AAA: файл по маске без канонического имени слепком не считается —
    // он сирота, а не часть тома
    [Fact]
    public void SnapshotVolume_Orphans_Detected()
    {
        // Arrange
        var canonical = Write(CanonicalName(Taken(12)));
        var jobStamp = Write("snapshot-20261001-120000.db");
        var broken = Write("snapshot-broken.db");

        // Act
        var orphans = SnapshotVolume.Orphans(_dir);
        var canonicalFiles = SnapshotVolume.CanonicalFiles(_dir);

        // Assert
        orphans.Should().BeEquivalentTo([jobStamp, broken],
            "mask files without a canonical name are orphans");
        canonicalFiles.Should().Equal([canonical], "only the canonical file is a snapshot");
    }

    // AAA: уборка сирот удаляет их и пишет WARN с именем файла; канонический
    // слепок не трогается
    [Fact]
    public void SnapshotVolume_CleanupOrphans_Warns()
    {
        // Arrange
        var canonical = Write(CanonicalName(Taken(12)));
        var orphan = Write("snapshot-20261001-120000.db");
        var warnings = new List<string>();

        // Act
        SnapshotVolume.CleanupOrphans(_dir, warnings.Add);

        // Assert
        File.Exists(orphan).Should().BeFalse("the orphan is removed");
        File.Exists(canonical).Should().BeTrue("a canonical snapshot is not an orphan");
        warnings.Should().ContainSingle("exactly one orphan was removed")
            .Which.Should().Contain(Path.GetFileName(orphan),
                "the WARN names the removed file");
    }

    // AAA: уборка покрытых удаляет слепки, снятые не позже покрытия, и НЕ
    // трогает более новые (их ещё предстоит выгрузить)
    [Fact]
    public void SnapshotVolume_CleanupCovered_KeepsNewer()
    {
        // Arrange
        var older = Write(CanonicalName(Taken(11)));
        var covered = Write(CanonicalName(Taken(12)));
        var newer = Write(CanonicalName(Taken(13)));
        var warnings = new List<string>();

        // Act
        SnapshotVolume.CleanupCovered(_dir, Taken(12), warnings.Add);

        // Assert
        File.Exists(older).Should().BeFalse("taken 11 is covered by taken 12");
        File.Exists(covered).Should().BeFalse("taken 12 is covered by taken 12");
        File.Exists(newer).Should().BeTrue("taken 13 is newer than the coverage");
        warnings.Should().BeEmpty("removal succeeded — nothing to warn about");
    }

    // AAA: чужие файлы (не по маске) не считаются ни слепками, ни сиротами;
    // канонические — Ordinal по возрастанию (последний = новейший)
    [Fact]
    public void SnapshotVolume_CanonicalFiles_IgnoreForeign()
    {
        // Arrange
        Write("other.db");
        Write("snapshot-notes.txt");
        Write(CanonicalName(Taken(13)));
        Write(CanonicalName(Taken(11)));
        Write(CanonicalName(Taken(12)));

        // Act
        var canonicalFiles = SnapshotVolume.CanonicalFiles(_dir);

        // Assert
        canonicalFiles.Select(Path.GetFileName).Should().Equal(
            [CanonicalName(Taken(11)), CanonicalName(Taken(12)), CanonicalName(Taken(13))],
            "canonical files are ordered Ordinal ascending");
        SnapshotVolume.Orphans(_dir).Should().BeEmpty("foreign files are not orphans");
        SnapshotVolume.LatestCanonicalFile(_dir).Should().Be(
            Path.Combine(_dir, CanonicalName(Taken(13))), "the newest canonical file is last");
    }

    private static long Taken(int hour) =>
        new DateTimeOffset(2026, 10, 1, hour, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private static string CanonicalName(long taken) =>
        Path.GetFileName(EtcdSnapshotName.BuildKey(taken, revision: 4821, Hash));

    private string Write(string fileName)
    {
        var path = Path.Combine(_dir, fileName);
        File.WriteAllText(path, "snapshot-bytes");
        return path;
    }
}
