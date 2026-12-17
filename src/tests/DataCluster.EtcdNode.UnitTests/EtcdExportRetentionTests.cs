using DataCluster.EtcdNode.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Ретенция по объектам (§4): из листинга префикса
// etcd/ удаляются только канонические объекты старше последних N. Единственный
// список guard'ов: текущий объект выгрузки, объект с максимальным LastModified
// (часы узла откатились — свежайший не уничтожаем) и объекты не старее
// последнего покрытия (last_object). Ключи вне канонического формата не
// удаляются и не считаются (V11).
public class EtcdExportRetentionTests
{
    private const string Hash = "3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621";

    private static readonly long Base = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    // Часовая метка снятия: разные часы — разные штампы имени.
    private static long Taken(int hourOffset) => Base + hourOffset * 3600L;

    private static string Key(long taken, long revision) => EtcdSnapshotName.BuildKey(taken, revision, Hash);

    // LastModified по умолчанию растёт вместе с меткой снятия — как у живого S3.
    private static EtcdS3Object Obj(long taken, long revision = 1, DateTimeOffset? lastModified = null)
        => new(Key(taken, revision), 100, lastModified ?? DateTimeOffset.UnixEpoch.AddSeconds(taken - Base));

    // AAA: за лимитом удаляются ровно старейшие, порядок — Ordinal по ключу
    [Fact]
    public void Select_OverLimit_ReturnsOnlyOldest()
    {
        // Arrange — 5 канонических объектов, цель ретенции N=3
        var objects = new[] { Obj(Taken(0)), Obj(Taken(1)), Obj(Taken(2)), Obj(Taken(3)), Obj(Taken(4)) };

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects: 3);

        // Assert — ровно 2 старейших, новейшие 3 остаются
        stale.Should().Equal(Key(Taken(0), 1), Key(Taken(1), 1));
    }

    // AAA: единственный объект не удаляется ни при какой цели ретенции
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Select_OneObject_NeverDeleted(int retentionObjects)
    {
        // Arrange
        var objects = new[] { Obj(Taken(0)) };

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects);

        // Assert
        stale.Should().BeEmpty();
    }

    // AAA: текущий объект выгрузки защищён, даже если он старейший по имени
    [Fact]
    public void Select_CurrentObject_Guarded()
    {
        // Arrange — N=1: без guard'а ушли бы 4 старейших
        var objects = new[] { Obj(Taken(0)), Obj(Taken(1)), Obj(Taken(2)), Obj(Taken(3)), Obj(Taken(4)) };
        var currentKey = Key(Taken(0), 1);

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects: 1, currentKey: currentKey);

        // Assert
        stale.Should().NotContain(currentKey);
        stale.Should().Equal(Key(Taken(1), 1), Key(Taken(2), 1), Key(Taken(3), 1));
    }

    // AAA: объект с максимальным LastModified не удаляется, даже если имя старое
    // (часы узла откатились — свежайший по серверным часам S3 обязан выжить)
    [Fact]
    public void Select_MaxLastModified_Guarded()
    {
        // Arrange — максимум LastModified у старейшего по имени
        var newestByClock = DateTimeOffset.UnixEpoch.AddDays(10);
        var objects = new[]
        {
            Obj(Taken(0), lastModified: newestByClock),
            Obj(Taken(1)),
            Obj(Taken(2)),
            Obj(Taken(3)),
            Obj(Taken(4)),
        };

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects: 2);

        // Assert — за лимитом трое старейших по имени, но старейший под guard'ом
        // максимума LastModified: удаляются ровно двое следующих
        stale.Should().Equal(Key(Taken(1), 1), Key(Taken(2), 1));
        stale.Should().NotContain(Key(Taken(0), 1));
    }

    // AAA: объекты не старее последнего покрытия защищены (guard направлен на
    // ключи >= last_object: last_object почти максимум листинга)
    [Fact]
    public void Select_NotOlderThanLastObject_Guarded()
    {
        // Arrange — N=2: без guard'а ушли бы 3 старейших
        var objects = new[] { Obj(Taken(0)), Obj(Taken(1)), Obj(Taken(2)), Obj(Taken(3)), Obj(Taken(4)) };
        var lastObjectKey = Key(Taken(2), 1);

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects: 2, lastObjectKey: lastObjectKey);

        // Assert — покрытие и всё новее него остаются
        stale.Should().Equal(Key(Taken(0), 1), Key(Taken(1), 1));
        stale.Should().NotContain(lastObjectKey);
    }

    // AAA: ключи вне канонического формата не удаляются и не участвуют в счёте
    [Fact]
    public void Select_ForeignKeys_Untouched()
    {
        // Arrange — 3 канонических (N=1) + посторонние ключи префикса
        var objects = new[]
        {
            Obj(Taken(0)),
            Obj(Taken(1)),
            Obj(Taken(2)),
            new EtcdS3Object("etcd/README", 10, DateTimeOffset.UnixEpoch),
            new EtcdS3Object("etcd/x.meta.json", 10, DateTimeOffset.UnixEpoch),
            new EtcdS3Object("etcd/snapshot-20261001-120000.db", 10, DateTimeOffset.UnixEpoch),
            new EtcdS3Object(
                $"etcd/snapshot-20261001-120000Z-r00000000000000000001-s{Hash.ToUpperInvariant()}-ok.db",
                10, DateTimeOffset.UnixEpoch),
        };

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects: 1);

        // Assert — удаляются только 2 старейших канонических
        stale.Should().Equal(Key(Taken(0), 1), Key(Taken(1), 1));
    }

    // AAA: объекты одной секунды упорядочены по ревизии (Ordinal-сортировка
    // ключа: штамп секунды, затем 20-значная ревизия)
    [Fact]
    public void Select_SameSecond_OrderedByRevision()
    {
        // Arrange — один штамп, ревизии 1..5; N=3
        var taken = Taken(0);
        var objects = new[]
        {
            Obj(taken, revision: 5, lastModified: DateTimeOffset.UnixEpoch.AddMinutes(5)),
            Obj(taken, revision: 3, lastModified: DateTimeOffset.UnixEpoch.AddMinutes(3)),
            Obj(taken, revision: 1, lastModified: DateTimeOffset.UnixEpoch.AddMinutes(1)),
            Obj(taken, revision: 4, lastModified: DateTimeOffset.UnixEpoch.AddMinutes(4)),
            Obj(taken, revision: 2, lastModified: DateTimeOffset.UnixEpoch.AddMinutes(2)),
        };

        // Act
        var stale = EtcdExportRetention.Select(objects, retentionObjects: 3);

        // Assert — старейшие по ревизии, а не по порядку в листинге
        stale.Should().Equal(Key(taken, 1), Key(taken, 2));
    }
}
