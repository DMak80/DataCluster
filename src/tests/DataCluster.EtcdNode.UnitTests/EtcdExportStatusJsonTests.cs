using DataCluster.EtcdNode.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Статус-ключ /etcd/snapshots (arch/etcdnode/00-etcd-contract.md §3): сериализация OK/FAILED
// (FAILED сохраняет поля последнего успеха), толерантный парсинг, IsBehind-детект.
public class EtcdExportStatusJsonTests
{
    // SHA-256 канонического примера (64 hex в нижнем регистре).
    private const string Hash =
        "3f9a1c0d5b7e2468ace0193b4d7f6502c8b1e4a7d0396f2b5c8e1a4d7f039621";

    // AAA: OK-ключ — полный формат канона §3.1; last_uploaded_unix — метка
    // ПОКРЫТОГО слепка, не время put-запроса (§3.1)
    [Fact]
    public void Ok_FullFormat()
    {
        // Act
        var json = EtcdSnapshotStatusJson.Ok(
            coveredTakenUnix: 1759330000, lastObject: "etcd/snapshot-20261001-120000.db",
            lastSha256: "abc123", sizeBytes: 2048, intervalMin: 360);

        // Assert — snake_case-поля, error отсутствует
        json.Should().Contain("\"state\":\"OK\"")
            .And.Contain("\"last_uploaded_unix\":1759330000")
            .And.Contain("\"last_object\":\"etcd/snapshot-20261001-120000.db\"")
            .And.Contain("\"last_sha256\":\"abc123\"")
            .And.Contain("\"size_bytes\":2048")
            .And.Contain("\"interval_min\":360")
            .And.NotContain("\"error\"");
    }

    // AAA: FAILED сохраняет поля последнего успеха (оператор видит, насколько отстал)
    [Fact]
    public void Failed_KeepsLastSuccessFields()
    {
        // Arrange
        var lastOk = EtcdSnapshotStatusJson.Parse(EtcdSnapshotStatusJson.Ok(
            1759330000, "etcd/snapshot-20261001-120000.db", "abc123", 2048, 360))!;

        // Act
        var json = EtcdSnapshotStatusJson.Failed(lastOk, "S3 put: connection refused", 360);

        // Assert
        json.Should().Contain("\"state\":\"FAILED\"")
            .And.Contain("\"error\":\"S3 put: connection refused\"")
            .And.Contain("\"last_uploaded_unix\":1759330000")
            .And.Contain("\"last_sha256\":\"abc123\"");
    }

    // AAA: Failed без прошлого успеха — поля факта отсутствуют, interval/error есть
    [Fact]
    public void Failed_WithoutLastSuccess_MinimalFormat()
    {
        // Act
        var json = EtcdSnapshotStatusJson.Failed(null, "boom", 360);

        // Assert
        json.Should().Contain("\"state\":\"FAILED\"")
            .And.Contain("\"error\":\"boom\"")
            .And.NotContain("\"last_uploaded_unix\"")
            .And.NotContain("\"last_sha256\"");
    }

    // AAA: парсинг толерантен к отсутствующим полям; битый JSON → null
    [Fact]
    public void Parse_Tolerant_AndBroken()
    {
        // Act/Assert — валидный минимальный ключ
        var parsed = EtcdSnapshotStatusJson.Parse("""{"state":"OK","interval_min":60}""");
        var status = parsed!; // Parse возвращает nullable-ссылку (не Nullable<T>): .Value нет
        status.State.Should().Be("OK");
        status.LastUploadedUnix.Should().BeNull();
        // Act/Assert — битый JSON → null (панель/парсер молчат)
        EtcdSnapshotStatusJson.Parse("{not json").Should().BeNull();
    }

    // AAA: IsBehind — FAILED/ключа нет/локальный новее подтверждённого покрытия
    // (uploaded = метка ПОКРЫТОГО слепка — инвариант §3.5 п.1: каждый успешный
    // проход sink'а продвигает поле, отставание закрывает)
    [Theory]
    [InlineData("FAILED", 1759330100, 1759330000, true)]   // FAILED — всегда отстаёт
    [InlineData("OK", 1759330100, 1759330000, true)]       // локальный слепок снят позже покрытия
    [InlineData("OK", 1759330000, 1759330100, false)]      // покрытие свежее локального — здорово
    public void IsBehind_Detects(string state, long localTaken, long uploaded, bool expected)
    {
        // Arrange
        EtcdSnapshotStatus? status = new(state, uploaded, null, "abc", 1, 360, null);

        // Act
        var behind = EtcdSnapshotStatus.IsBehind(status, localTaken);

        // Assert
        behind.Should().Be(expected);
    }

    // AAA: ключа нет вовсе — отстаёт; ключа нет И локальных слепков нет —
    // не отстаёт (граница: пустой контур без выгрузок — не FAILED-состояние)
    [Fact]
    public void IsBehind_NoKey()
    {
        // Act/Assert
        EtcdSnapshotStatus.IsBehind(null, 1759330100).Should().BeTrue("no status key with local snapshots present — the upload lags");
        EtcdSnapshotStatus.IsBehind(null, null).Should().BeFalse(
            "no key and no local snapshots — nothing to catch up, healthy idle");
    }

    // AAA: время покрытия берётся ТОЛЬКО из канонического имени слепка
    // (etcd/snapshot-<yyyyMMdd-HHmmss>Z-r<20>-s<64>-ok.db): штамп снятия
    // SnapshotJob (snapshot-<yyyyMMdd-HHmmss>.db) каноническим именем не
    // является и времени покрытия не даёт
    [Fact]
    public void TakenUnixFromName_FromCanonicalName()
    {
        // Arrange
        var taken = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var canonical = EtcdSnapshotName.BuildKey(taken, 4821, Hash);

        // Act/Assert
        EtcdSnapshotStatus.TakenUnixFromName(canonical)
            .Should().Be(taken, "canonical name carries the covered snapshot time");
        EtcdSnapshotStatus.TakenUnixFromName(Path.GetFileName(canonical)).Should().Be(taken);

        // штамп SnapshotJob и чужое имя — не канон, времени покрытия нет
        EtcdSnapshotStatus.TakenUnixFromName("snapshot-20261001-120000.db").Should().BeNull(
            "the SnapshotJob stamp is not a canonical snapshot name");
        EtcdSnapshotStatus.TakenUnixFromName("other.db").Should().BeNull();
    }

    // AAA: константа ключа — единый домен /etcd/* (arch/etcdnode/00-etcd-contract.md §1);
    // старый ключ /etcdnode/snapshots не читается и не пишется
    [Fact]
    public void Key_IsEtcdNodeDomain()
    {
        // Act/Assert
        EtcdSnapshotStatusJson.Key.Should().Be("/etcd/snapshots");
    }
}
