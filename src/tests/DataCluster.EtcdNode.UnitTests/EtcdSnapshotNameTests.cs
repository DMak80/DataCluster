using DataCluster.EtcdNode.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Каноническое имя DR-слепка etcd — единственный носитель формата
// (§4):
// etcd/snapshot-<yyyyMMdd-HHmmss>Z-r<20 цифр>-s<64 hex>-ok.db.
// В имени: время снятия UTC, ревизия etcd, SHA-256 содержимого, признак
// полноты. Штамп SnapshotJob (snapshot-<yyyyMMdd-HHmmss>.db) каноническим
// именем не является.
public class EtcdSnapshotNameTests
{
    // Хеш канонического примера канона (64 hex в нижнем регистре).
    private const string Hash =
        "3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621";

    private static long Unix(int year, int month, int day, int hour, int minute, int second)
        => new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero).ToUnixTimeSeconds();

    // AAA: точная грамматика канона на конкретном примере
    [Fact]
    public void BuildKey_ExactGrammar()
    {
        // Act
        var key = EtcdSnapshotName.BuildKey(Unix(2026, 11, 13, 10, 45, 12), 4821, Hash);

        // Assert — поля строго в порядке канона, ключ целиком
        key.Should().Be(
            "etcd/snapshot-20261113-104512Z-r00000000000000004821-s" + Hash + "-ok.db");
        key.Length.Should().Be(124, "key length is fixed by the grammar");
    }

    // AAA: время в имени — ВСЕГДА UTC: один и тот же инстант в разных
    // часовых поясах машины даёт одно и то же имя
    [Fact]
    public void BuildKey_Utc_NotLocal()
    {
        // Arrange — 23:30 UTC = 04:30+05:00 следующего дня (тот же инстант)
        var utc = new DateTimeOffset(2026, 11, 13, 23, 30, 0, TimeSpan.Zero);
        var shifted = new DateTimeOffset(2026, 11, 14, 4, 30, 0, TimeSpan.FromHours(5));

        // Act
        var fromUtc = EtcdSnapshotName.BuildKey(utc.ToUnixTimeSeconds(), 1, Hash);
        var fromShifted = EtcdSnapshotName.BuildKey(shifted.ToUnixTimeSeconds(), 1, Hash);

        // Assert — штамп UTC независимо от TZ машины, а не локальное время
        fromUtc.Should().Contain("snapshot-20261113-233000Z");
        fromShifted.Should().Be(fromUtc);
    }

    // AAA: ревизия — ровно 20 десятичных цифр с ведущими нулями
    // (Ordinal-порядок имён = числовой порядок ревизий)
    [Fact]
    public void BuildKey_Revision_20Digits()
    {
        // Act
        var small = EtcdSnapshotName.BuildKey(Unix(2026, 10, 1, 12, 0, 0), 7, Hash);
        var max = EtcdSnapshotName.BuildKey(Unix(2026, 10, 1, 12, 0, 0), long.MaxValue, Hash);

        // Assert
        small.Should().Contain("-r00000000000000000007-");
        max.Should().Contain("-r09223372036854775807-");
    }

    // AAA: хеш в имени — нижний hex; вход в верхнем регистре приводится
    [Fact]
    public void BuildKey_HashIsLowerHex_Lowered()
    {
        // Act
        var key = EtcdSnapshotName.BuildKey(Unix(2026, 10, 1, 12, 0, 0), 1, Hash.ToUpperInvariant());

        // Assert
        key.Should().Contain("-s" + Hash + "-ok.db");
        EtcdSnapshotName.TryParseKey(key, out _, out _, out var parsedHash).Should().BeTrue(
            "lowered hash stays canonical");
        parsedHash.Should().Be(Hash);
    }

    // AAA: имя — чистая функция входа (идемпотентно)
    [Fact]
    public void BuildKey_Idempotent()
    {
        // Arrange
        var taken = Unix(2026, 10, 1, 12, 0, 0);

        // Act/Assert
        EtcdSnapshotName.BuildKey(taken, 42, Hash)
            .Should().Be(EtcdSnapshotName.BuildKey(taken, 42, Hash));
    }

    // AAA: разбор канонического ключа восстанавливает все три поля
    [Fact]
    public void TryParse_RoundTrip()
    {
        // Arrange
        var taken = Unix(2026, 11, 13, 10, 45, 12);
        var key = EtcdSnapshotName.BuildKey(taken, 4821, Hash);

        // Act
        var keyOk = EtcdSnapshotName.TryParseKey(key, out var keyTaken, out var keyRevision, out var keyHash);
        var fileOk = EtcdSnapshotName.TryParse(
            Path.GetFileName(key), out var fileTaken, out var fileRevision, out var fileHash);

        // Assert
        keyOk.Should().BeTrue();
        keyTaken.Should().Be(taken);
        keyRevision.Should().Be(4821);
        keyHash.Should().Be(Hash);
        fileOk.Should().BeTrue("canonical file name (without etcd/ prefix) parses too");
        fileTaken.Should().Be(taken);
        fileRevision.Should().Be(4821);
        fileHash.Should().Be(Hash);
    }

    // AAA: штамп SnapshotJob разбирается ТОЛЬКО своей функцией; каноническое
    // имя — не штамп, штамп — не каноническое имя
    [Fact]
    public void TryParseJobFileStamp_OnlyJobStamp()
    {
        // Arrange
        var taken = Unix(2026, 10, 1, 12, 0, 0);
        var canonical = Path.GetFileName(EtcdSnapshotName.BuildKey(taken, 1, Hash));

        // Act/Assert — штамп снятия SnapshotJob
        EtcdSnapshotName.TryParseJobFileStamp("snapshot-20261001-120000.db", out var stampTaken)
            .Should().BeTrue();
        stampTaken.Should().Be(taken);
        // каноническое имя штампом не является (длина/формат другие)
        EtcdSnapshotName.TryParseJobFileStamp(canonical, out _).Should().BeFalse();
        // и наоборот: штамп не каноническое имя
        EtcdSnapshotName.TryParse("snapshot-20261001-120000.db", out _, out _, out _)
            .Should().BeFalse();
        EtcdSnapshotName.TryParseJobFileStamp("snapshot-20261001-1200.db", out _).Should().BeFalse();
    }

    // AAA: ключи вне грамматики — не слепки (не считаются, не удаляются)
    [Theory]
    [InlineData("etcd/README")]
    [InlineData("etcd/snapshot-20261001-120000.db")]
    [InlineData("snapshot-20261001-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-ok.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-ok.db.meta.json")]
    [InlineData("etcd/snapshot-20261001-120000Z-r0000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-ok.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r000000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-ok.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f03962-ok.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f0396210-ok.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r00000000000000000001-s3F9A1C0D5B7E2468ACE0193B4D7F6502C8B1E4A7D0396F2B5C8E1A4D7F039621-ok.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-partial.db")]
    [InlineData("etcd/snapshot-20261001-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-ok.db.extra")]
    [InlineData("etcd/snapshot-20261301-120000Z-r00000000000000000001-s3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621-ok.db")]
    public void TryParseKey_Foreign_False(string key)
    {
        // Act
        var parsed = EtcdSnapshotName.TryParseKey(key, out _, out _, out _);

        // Assert
        parsed.Should().BeFalse("key outside the canonical grammar is not a snapshot");
    }

    // AAA: каноническое имя штампом снятия SnapshotJob НЕ является, и разбор
    // штампа не отдаёт из него метку (out-параметр остаётся пустым)
    [Fact]
    public void TryParseJobFileStamp_RejectsCanonical()
    {
        // Arrange — каноническое имя (другая грамматика: суффиксы/длина)
        var canonical = Path.GetFileName(
            EtcdSnapshotName.BuildKey(Unix(2026, 10, 1, 12, 0, 0), 1, Hash));

        // Act
        var parsed = EtcdSnapshotName.TryParseJobFileStamp(canonical, out var takenUnix);

        // Assert — не штамп, метка не заполнена
        parsed.Should().BeFalse("canonical name is not a job file stamp");
        takenUnix.Should().Be(0, "rejected name leaves the out-parameter empty");
    }

    // AAA: ключ вида «объекта сведений» (старый формат пары) — не слепок:
    // отдельного файла сведений не существует, ретенция/восстановление его не видят
    [Fact]
    public void TryParseKey_MetaJsonLike_False()
    {
        // Arrange — .meta.json и рядом лежащие формы старой пары
        var canonical = EtcdSnapshotName.BuildKey(Unix(2026, 10, 1, 12, 0, 0), 1, Hash);
        string[] metaLike = [$"{canonical}.meta.json", "etcd/snapshot.meta.json", "etcd/.meta.json"];

        // Act/Assert — ни один не разобран, out-параметры пустые
        foreach (var key in metaLike)
        {
            EtcdSnapshotName.TryParseKey(key, out var taken, out var revision, out var sha)
                .Should().BeFalse("meta-json key {0} is not a snapshot", key);
            taken.Should().Be(0);
            revision.Should().Be(0);
            sha.Should().BeEmpty();
        }
    }

    // AAA: Ordinal-порядок ключей = хронология снятия; при совпадении секунды
    // порядок разрешает ревизия (сортировка массива, а не попарное сравнение)
    [Fact]
    public void OrdinalOrder_Chronology_AndRevisionBreaksSecond()
    {
        // Arrange — перемешанный ряд: два снятия одной секунды и более позднее
        var taken = Unix(2026, 11, 13, 10, 45, 12);
        var first = EtcdSnapshotName.BuildKey(taken, 100, Hash);
        var secondSameSecond = EtcdSnapshotName.BuildKey(taken, 101, Hash);
        var later = EtcdSnapshotName.BuildKey(taken + 1, 1, Hash);

        // Act
        var ordered = new[] { later, secondSameSecond, first }
            .Order(StringComparer.Ordinal).ToArray();

        // Assert — хронология, затем ревизия внутри одной секунды
        ordered.Should().Equal([first, secondSameSecond, later],
            "ordinal order of keys is the chronology of takes");
    }

    // AAA: Ordinal-максимум ключей = новейшее снятие: время идёт первым
    // полем, ревизия разрешает совпадение секунды
    [Fact]
    public void OrdinalMax_IsNewest()
    {
        // Arrange
        var taken = Unix(2026, 11, 13, 10, 45, 12);
        var older = EtcdSnapshotName.BuildKey(taken, 100, Hash);
        var newerSameSecond = EtcdSnapshotName.BuildKey(taken, 101, Hash);
        var newest = EtcdSnapshotName.BuildKey(taken + 1, 1, Hash);

        // Act/Assert — позднее снятие больше по Ordinal; при той же секунде
        // бо́льшая ревизия сортируется позже
        string.CompareOrdinal(older, newerSameSecond).Should().BeNegative();
        string.CompareOrdinal(newerSameSecond, newest).Should().BeNegative();
        new[] { older, newest, newerSameSecond }.Max(StringComparer.Ordinal).Should().Be(newest);
    }
}
