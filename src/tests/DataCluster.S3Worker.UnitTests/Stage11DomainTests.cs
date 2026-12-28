using System.Text;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Модели и толерантные парсеры этапа 11 (arch/s3-clusters/02-keys.md §2,
// 03-observation-statuses.md §2, 08-coordination.md §1, arch/s3worker/07-api.md §1).
public sealed class Stage11DomainTests
{
    private static SettingsReadItem Item(string key, string json, ulong modRevision = 1)
        => new(key, Convert.ToBase64String(Encoding.UTF8.GetBytes(json)), modRevision, 1);

    private static SettingsReadItem BrokenB64(string key)
        => new(key, "not-base64!!!", 1, 1);

    [Fact]
    public void Links_CanonicalPartialGraphParses()
    {
        // Канонический частичный граф из arch/s3-clusters/02-keys.md §2.
        const string json = """[{"a":"east1","b":"east2"},{"a":"east1","b":"west1"}]""";
        var parsed = DomainValidation.TryParseLinks(json).Throw().Value;

        parsed.Should().Equal(
            new LinkPair("east1", "east2"),
            new LinkPair("east1", "west1"));
        DomainValidation.IsValidLinks(parsed, ["east1", "east2", "west1"]).Should().BeTrue();

        // Обёртка тела PUT /api/s3/clusters/{c}/links (arch/s3worker/07-api.md §1).
        var request = DomainJson.TryParse<LinksRequest>("""{"links":[{"a":"east1","b":"east2"}]}""")
            .Throw().Value;
        request.Links.Should().Equal(new LinkPair("east1", "east2"));
        DomainJson.Canonical(request).Should().Contain("\"links\"");
    }

    [Fact]
    public void Links_RejectsSelfLoopAndDuplicatePairs()
    {
        var nodeNames = new[] { "east1", "east2", "west1" };

        DomainValidation.IsValidLinks([new LinkPair("east1", "east1")], nodeNames).Should().BeFalse();
        DomainValidation.IsValidLinks(
            [new LinkPair("east1", "east2"), new LinkPair("east1", "east2")], nodeNames)
            .Should().BeFalse();
        // Пары уникальны как неупорядоченные (Ordinal).
        DomainValidation.IsValidLinks(
            [new LinkPair("east1", "east2"), new LinkPair("east2", "east1")], nodeNames)
            .Should().BeFalse();
        DomainValidation.IsValidLinks(
            [new LinkPair("east1", "east2"), new LinkPair("west1", "east1")], nodeNames)
            .Should().BeTrue();
    }

    [Fact]
    public void Links_RejectsUnknownNodeNames()
    {
        var nodeNames = new[] { "east1", "east2" };

        DomainValidation.IsValidLinks([new LinkPair("east1", "west1")], nodeNames).Should().BeFalse();
        DomainValidation.IsValidLinks([new LinkPair("EAST1", "east2")], nodeNames).Should().BeFalse();
        DomainValidation.IsValidLinks([new LinkPair("east1", "east2")], nodeNames).Should().BeTrue();
    }

    [Fact]
    public void Links_BrokenJsonIsDiagnostic()
    {
        const string body = """[{"a":"east1","b":"secret_value"}]""";
        var broken = DomainValidation.TryParseLinks("""[{"a":"east1", """);
        broken.IsSuccess.Should().BeFalse();
        broken.Error!.Message.Should().NotContain("east1");

        var malformed = DomainValidation.TryParseLinks(body + " trailing");
        malformed.IsSuccess.Should().BeFalse();
        malformed.Error!.Message.Should().NotContain("secret_value");

        var state = SettingsRepository.BuildDomainState("demo", new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            ["/s3/clusters/demo/links"] = BrokenB64("/s3/clusters/demo/links"),
        });
        state.Links.Should().BeNull();
        state.LinksError.Should().NotBeNullOrWhiteSpace();
        state.LinksError.Should().NotContain("not-base64!!!");
    }

    [Fact]
    public void Denylist_CanonicalArrayParses()
    {
        // Канонический denylist — массив имён (arch/s3-clusters/02-keys.md §2).
        DomainValidation.TryParseDenylist("""["west1"]""").Throw().Value.Should().Equal("west1");
        DomainValidation.TryParseDenylist("[]").Throw().Value.Should().BeEmpty();
        DomainValidation.TryParseDenylist("""["west1","east2"]""")
            .Throw().Value.Should().Equal("west1", "east2");
    }

    [Fact]
    public void Denylist_BrokenJsonIsDiagnostic()
    {
        const string body = """["secret_node_name"]""";
        var broken = DomainValidation.TryParseDenylist("""{"name":"west1"}""");
        broken.IsSuccess.Should().BeFalse();
        broken.Error!.Message.Should().NotContain("west1");

        var state = SettingsRepository.BuildDomainState("demo", new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            ["/s3/clusters/demo/denylist"] = Item("/s3/clusters/demo/denylist", body + " trailing"),
        });
        state.Denylist.Should().BeNull();
        state.DenylistError.Should().NotBeNullOrWhiteSpace();
        state.DenylistError.Should().NotContain("secret_node_name");
    }

    [Fact]
    public void Connectivity_OkAndDegradedAggregatesParse()
    {
        // Канонический OK-агрегат из arch/s3-clusters/03-observation-statuses.md §2.
        const string okJson = """
            {"state":"OK","checked_unix":1760156900,
             "links":{"node1":{"node2":"ok","node3":"ok"},
                      "node2":{"node1":"ok","node3":"ok"},
                      "node3":{"node1":"ok","node2":"ok"}}}
            """;
        var ok = DomainValidation.TryParseConnectivity(okJson).Throw().Value;
        ok.State.Should().Be(ConnectivityStatus.StateOk);
        ok.CheckedUnix.Should().Be(1760156900);
        ok.Links.Should().ContainKey("node1").WhoseValue.Should().ContainKey("node2").WhoseValue.Should().Be("ok");
        ok.ProbeError.Should().BeNull();

        const string degradedJson = """
            {"state":"DEGRADED","checked_unix":1760156910,
             "links":{"node1":{"node2":"ok","node3":"offline"}}}
            """;
        var degraded = DomainValidation.TryParseConnectivity(degradedJson).Throw().Value;
        degraded.State.Should().Be(ConnectivityStatus.StateDegraded);
        degraded.Links!["node1"]["node3"].Should().Be("offline");

        var down = DomainValidation.TryParseConnectivity(
            """{"state":"DOWN","checked_unix":1760156920,"links":{}}""").Throw().Value;
        down.State.Should().Be(ConnectivityStatus.StateDown);
        down.CheckedUnix.Should().Be(1760156920);
    }

    [Fact]
    public void Connectivity_ProbeErrorPreservesState()
    {
        // При отказе прохода диагностика не подменяет последний достоверный агрегат.
        const string json = """
            {"state":"DEGRADED","checked_unix":1760156900,
             "links":{"node1":{"node2":"ok","node3":"offline"}},
             "probe_error":"peer request timed out"}
            """;
        var parsed = DomainValidation.TryParseConnectivity(json).Throw().Value;

        parsed.ProbeError.Should().Be("peer request timed out");
        parsed.State.Should().Be(ConnectivityStatus.StateDegraded);
        parsed.CheckedUnix.Should().Be(1760156900);
        parsed.Links!["node1"]["node3"].Should().Be("offline");
    }

    [Fact]
    public void Sync_SyncedAndDivergedPairsParse()
    {
        // Канонический SYNCED-агрегат из arch/s3-clusters/03-observation-statuses.md §2.
        const string syncedJson = """
            {"state":"SYNCED","checked_unix":1760156900,
             "pairs":[{"from":"node1","to":"node2","missing":0,"extra":0},
                      {"from":"node1","to":"node3","missing":0,"extra":0},
                      {"from":"node2","to":"node3","missing":0,"extra":0}]}
            """;
        var synced = DomainValidation.TryParseSyncStatus(syncedJson).Throw().Value;
        synced.State.Should().Be(SyncStatus.StateSynced);
        synced.CheckedUnix.Should().Be(1760156900);
        synced.Pairs.Should().HaveCount(3);
        synced.Pairs![0].Should().Be(new SyncPairDiff("node1", "node2", 0, 0, null, null));
        synced.LastError.Should().BeNull();

        const string divergedJson = """
            {"state":"DIVERGED","checked_unix":1760156910,
             "pairs":[{"from":"node1","to":"node2","missing":7,"extra":2,
                       "lag_bytes":1024,"lag_objects":9}],
             "last_error":"sync report unavailable"}
            """;
        var diverged = DomainValidation.TryParseSyncStatus(divergedJson).Throw().Value;
        diverged.State.Should().Be(SyncStatus.StateDiverged);
        diverged.Pairs.Should().ContainSingle().Which.Should().Be(
            new SyncPairDiff("node1", "node2", 7, 2, 1024, 9));
        diverged.LastError.Should().Be("sync report unavailable");

        var lagging = DomainValidation.TryParseSyncStatus(
            """{"state":"LAGGING","checked_unix":1760156920,"pairs":[]}""").Throw().Value;
        lagging.State.Should().Be(SyncStatus.StateLagging);
    }

    [Fact]
    public void Sync_UnknownStateFieldsAreTolerated()
    {
        const string json = """
            {"state":"SYNCED","checked_unix":1760156900,"future_root":true,
             "pairs":[{"from":"node1","to":"node2","missing":0,"extra":0,
                       "future_pair":"value"}]}
            """;
        var parsed = DomainValidation.TryParseSyncStatus(json).Throw().Value;

        parsed.State.Should().Be(SyncStatus.StateSynced);
        parsed.CheckedUnix.Should().Be(1760156900);
        parsed.Pairs.Should().ContainSingle().Which.Should().Be(
            new SyncPairDiff("node1", "node2", 0, 0, null, null));
    }

    [Fact]
    public void RequestStamp_ProbeAndRotationParse()
    {
        const string json = """{"requested_unix":1760156900,"requested_by":"panel"}""";
        var stamp = DomainValidation.TryParseRequestStamp(json).Throw().Value;
        stamp.Should().Be(new RequestStamp(1760156900, "panel"));

        var state = SettingsRepository.BuildDomainState("demo", new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            ["/s3worker/probes/demo"] = Item("/s3worker/probes/demo", json),
            ["/s3worker/rotations/demo"] = Item("/s3worker/rotations/demo",
                """{"requested_unix":1760157000,"requested_by":"adminpanel","future":1}"""),
        });
        state.ProbeRequest.Should().Be(new RequestStamp(1760156900, "panel"));
        state.RotationRequest.Should().Be(new RequestStamp(1760157000, "adminpanel"));
        state.UnknownKeys.Should().BeEmpty();
    }

    [Fact]
    public void Domain_Stage11KeysMappedWithoutUnknownKeys()
    {
        var raw = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            ["/s3/clusters/demo/config"] = Item("/s3/clusters/demo/config",
                """{"platform":"owns3","nodes":2,"created_unix":1760156800}"""),
            ["/s3/clusters/demo/links"] = Item("/s3/clusters/demo/links",
                """[{"a":"east1","b":"east2"}]"""),
            ["/s3/clusters/demo/denylist"] = Item("/s3/clusters/demo/denylist", """["west1"]"""),
            ["/s3/clusters/demo/connectivity"] = Item("/s3/clusters/demo/connectivity",
                """{"state":"OK","checked_unix":1760156900,"links":{"east1":{"east2":"ok"}}}"""),
            ["/s3/clusters/demo/sync"] = Item("/s3/clusters/demo/sync",
                """{"state":"SYNCED","checked_unix":1760156900,"pairs":[]}"""),
            ["/s3worker/probes/demo"] = Item("/s3worker/probes/demo",
                """{"requested_unix":1760156900,"requested_by":"panel"}"""),
            ["/s3worker/rotations/demo"] = Item("/s3worker/rotations/demo",
                """{"requested_unix":1760156901,"requested_by":"panel"}"""),
            ["/s3worker/portalloc/demo"] = Item("/s3worker/portalloc/demo",
                """{"east1":{"dns":"s3w-demo-east1","s3":9000}}"""),
            ["/s3worker/work/demo"] = Item("/s3worker/work/demo",
                """{"op":"mesh-governance","phase":"idle","updated_unix":1760156900}"""),
        };

        var state = SettingsRepository.BuildDomainState("demo", raw);

        state.UnknownKeys.Should().BeEmpty();
        state.Items.Should().HaveCount(raw.Count);
        state.Links.Should().Equal(new LinkPair("east1", "east2"));
        state.LinksError.Should().BeNull();
        state.Denylist.Should().Equal("west1");
        state.DenylistError.Should().BeNull();
        state.Connectivity!.State.Should().Be(ConnectivityStatus.StateOk);
        state.ConnectivityError.Should().BeNull();
        state.Sync!.State.Should().Be(SyncStatus.StateSynced);
        state.SyncError.Should().BeNull();
        state.ProbeRequest.Should().Be(new RequestStamp(1760156900, "panel"));
        state.RotationRequest.Should().Be(new RequestStamp(1760156901, "panel"));
    }
}
