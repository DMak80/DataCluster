using System.Text.Json;
using DataCluster.EtcdNode.Core.Workers;

namespace DataCluster.EtcdNode.UnitTests.Workers;

// Границы доменов /s3/clusters/ и /s3worker/ и формат base64
// (arch/etcdnode/00-etcd-contract.md §1–§2, 07-api.md §2, 09-api-sections.md §2).
public class S3WorkerSettingsKeysTests
{
    [Fact]
    public void IsDomainKey_AllowsOnlyInsideTwoDomains_WithNonEmptyTail()
    {
        string[] allowed =
        [
            "/s3/clusters/c1/config",
            "/s3worker/leader",
            "/s3worker/claims/c1",
        ];
        string?[] rejected =
        [
            "/s3/clusters/",
            "/s3worker/",
            "/s3/clusters",
            "/s3worker",
            "/settings/x",
            "/workers/x",
            "/etcd/config",
            "s3/clusters/c1/config",
            "/s3/clusters-extra/x",
            "/s3worker-extra/x",
            "",
            null,
        ];

        foreach (var key in allowed)
            S3WorkerSettingsKeys.IsDomainKey(key).Should().BeTrue($"ключ {key} должен быть разрешён");

        foreach (var key in rejected)
            S3WorkerSettingsKeys.IsDomainKey(key).Should().BeFalse($"ключ {key ?? "<null>"} должен быть отклонён");
    }

    [Fact]
    public void IsDomainPrefix_AllowsDomainRoots_RejectsOutsideAndWithoutLeadingSlash()
    {
        string[] allowed =
        [
            "/s3/clusters/",
            "/s3worker/",
            "/s3/clusters/c1/",
            "/s3/clusters/c1/config",
            "/s3worker/leader",
        ];
        string?[] rejected =
        [
            "/s3/clusters",
            "/s3worker",
            "/s3",
            "/settings/",
            "/workers/",
            "/etcd/",
            "/api/",
            "s3/clusters/",
            "",
            null,
        ];

        foreach (var prefix in allowed)
            S3WorkerSettingsKeys.IsDomainPrefix(prefix).Should().BeTrue($"префикс {prefix} должен быть разрешён");

        foreach (var prefix in rejected)
            S3WorkerSettingsKeys.IsDomainPrefix(prefix).Should().BeFalse($"префикс {prefix ?? "<null>"} должен быть отклонён");
    }

    [Fact]
    public void IsValidBase64_AcceptsEmptyAndValid_RejectsWhitespaceAndGarbage()
    {
        string?[] allowed = ["", "e30=", "AQID"];
        string?[] rejected = ["!!!", "e30= ", "ab c", "A", null];

        foreach (var value in allowed)
            S3WorkerSettingsKeys.IsValidBase64(value).Should().BeTrue($"значение {value} должно быть валидным base64");

        foreach (var value in rejected)
            S3WorkerSettingsKeys.IsValidBase64(value).Should().BeFalse($"значение {value ?? "<null>"} должно быть отклонено");
    }

    [Fact]
    public void BucketKey_IsReadOnlyForChannel3_AndNotWritableOrDeletable()
    {
        S3WorkerSettingsKeys.BucketKey.Should().Be("/settings/s3worker/bucket");
        S3WorkerSettingsKeys.IsDomainPrefix(S3WorkerSettingsKeys.BucketKey).Should().BeTrue();
        S3WorkerSettingsKeys.IsDomainKey(S3WorkerSettingsKeys.BucketKey).Should().BeFalse();
        S3WorkerSettingsKeys.IsDeletePrefix(S3WorkerSettingsKeys.BucketKey).Should().BeFalse();
        S3WorkerSettingsKeys.IsDomainPrefix("/settings/s3worker/").Should().BeFalse();
        S3WorkerSettingsKeys.IsDomainPrefix("/settings/s3worker/etcd-backup/accesskey").Should().BeFalse();
    }

    [Fact]
    public void ValidationException_IsPublic()
    {
        typeof(S3WorkerValidationException).IsPublic.Should().BeTrue();
        typeof(Exception).IsAssignableFrom(typeof(S3WorkerValidationException)).Should().BeTrue();
        new S3WorkerValidationException("invalid key").Message.Should().Be("invalid key");
    }

    [Fact]
    public void DomainPrefixes_AreOrdinal_NotCaseInsensitive()
    {
        S3WorkerSettingsKeys.IsDomainKey("/S3/CLUSTERS/x").Should().BeFalse();
        S3WorkerSettingsKeys.IsDomainPrefix("/S3/CLUSTERS/x").Should().BeFalse();
        S3WorkerSettingsKeys.IsDomainKey("/s3worker/X").Should().BeTrue();
        S3WorkerSettingsKeys.IsDomainPrefix("/s3worker/X").Should().BeTrue();
    }

    [Fact]
    public void S3WorkerSettingItem_AndReadItem_RecordsExposeExpectedFields()
    {
        var setting = new S3WorkerSettingItem("/s3worker/leader", "e30=");
        setting.Key.Should().Be("/s3worker/leader");
        setting.ValueB64.Should().Be("e30=");

        var read = new S3WorkerReadItem("/s3/clusters/c1/config", "e30=", 7UL, 3UL);
        read.Key.Should().Be("/s3/clusters/c1/config");
        read.ValueB64.Should().Be("e30=");
        read.ModRevision.Should().Be(7UL);
        read.Version.Should().Be(3UL);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(read));
        json.RootElement.GetProperty("key").GetString().Should().Be(read.Key);
        json.RootElement.GetProperty("value_b64").GetString().Should().Be(read.ValueB64);
        json.RootElement.GetProperty("mod_revision").GetUInt64().Should().Be(7UL);
        json.RootElement.GetProperty("version").GetUInt64().Should().Be(3UL);
    }
}
