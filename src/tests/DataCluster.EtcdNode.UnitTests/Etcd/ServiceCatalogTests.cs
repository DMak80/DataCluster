using DataCluster.EtcdNode.Core.Etcd;

namespace DataCluster.EtcdNode.UnitTests.Etcd;

// Парсер деклараций /settings/services/** (arch/etcdnode/processes/e-services.md §2):
// невалидная декларация изолируется, валидные сортируются по имени.
public class ServiceCatalogTests
{
    private static SettingsDocument Doc(params (string Key, string Value)[] items)
        => SettingsDocument.From([.. items.Select(p => new DataCluster.Shared.Etcd.Client.Kv(p.Key, p.Value, 1))]);

    private static (string Key, string Value)[] ValidService(
        string name, string image = "probe:dev", bool apiClient = false)
    {
        var list = new List<(string, string)>
        {
            (SettingsKeys.ServiceImage(name), image),
            (SettingsKeys.ServicePortContainer(name, 0), "8080"),
            (SettingsKeys.ServicePortHost(name, 0), "18080"),
            (SettingsKeys.ServiceEnv(name, "FLAG"), "on"),
        };
        if (apiClient) list.Add((SettingsKeys.ServiceApiClient(name), "true"));
        return [.. list];
    }

    [Fact]
    public void ValidDeclaration_ParsesPortsEnvAndApiClient()
    {
        var catalog = ServiceCatalogParser.Parse(Doc(
        [
            .. ValidService("app", apiClient: true),
            (SettingsKeys.ServicePortContainer("app", 1), "9090"),
            (SettingsKeys.ServicePortHost("app", 1), "19090"),
            (SettingsKeys.ServiceEnv("app", "ARRAY__0"), "a"),
            (SettingsKeys.ServiceEnv("app", "ARRAY__1"), "b"),
            ($"{SettingsKeys.ServicesPrefix}app/unknown", "ignored"),
        ]));

        catalog.Services.Should().ContainSingle();
        var service = catalog.Services.Single();
        service.Name.Should().Be("app");
        service.Image.Should().Be("probe:dev");
        service.Count.Should().Be(1);
        service.Ports.Should().BeEquivalentTo([new ServicePort(8080, 18080), new ServicePort(9090, 19090)]);
        service.Env["FLAG"].Should().Be("on");
        service.Env["ARRAY__0"].Should().Be("a");
        service.Env["ARRAY__1"].Should().Be("b");
        service.ApiClient.Should().BeTrue();
        catalog.Invalid.Should().BeEmpty();
    }

    [Fact]
    public void Count_DefaultsToOne()
    {
        var catalog = ServiceCatalogParser.Parse(Doc([.. ValidService("app")]));
        catalog.Services.Should().ContainSingle().Which.Count.Should().Be(1);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("2")]
    [InlineData("bad")]
    public void Count_OtherThanOne_IsInvalid(string count)
    {
        var catalog = ServiceCatalogParser.Parse(Doc(
        [
            .. ValidService("app"),
            (SettingsKeys.ServiceCount("app"), count),
        ]));

        catalog.Services.Should().BeEmpty();
        catalog.Invalid.Should().ContainSingle().Which.Reason.Should().Contain(count);
    }

    [Fact]
    public void Image_MissingOrEmpty_IsInvalid()
    {
        var missing = ServiceCatalogParser.Parse(Doc((SettingsKeys.ServiceCount("app"), "1")));
        missing.Invalid.Should().ContainSingle().Which.Reason.Should().Contain("image");

        var empty = ServiceCatalogParser.Parse(Doc((SettingsKeys.ServiceImage("app"), "")));
        empty.Invalid.Should().ContainSingle().Which.Reason.Should().Contain("image");
    }

    [Fact]
    public void Ports_OutOfRangeOrNonNumeric_IsInvalid()
    {
        foreach (var value in new[] { "0", "65536", "bad" })
        {
            var catalog = ServiceCatalogParser.Parse(Doc(
            [
                .. ValidService("app"),
                (SettingsKeys.ServicePortContainer("app", 0), value),
            ]));
            catalog.Services.Should().BeEmpty($"container port '{value}' is invalid");
            catalog.Invalid.Should().ContainSingle();
        }
    }

    [Fact]
    public void PortPair_ContainerOnly_IsValidWithNullHost()
    {
        var catalog = ServiceCatalogParser.Parse(Doc(
        [
            (SettingsKeys.ServiceImage("app"), "probe:dev"),
            (SettingsKeys.ServicePortContainer("app", 0), "8080"),
        ]));

        catalog.Invalid.Should().BeEmpty();
        catalog.Services.Should().ContainSingle()
            .Which.Ports.Should().BeEquivalentTo([new ServicePort(8080, null)]);
    }

    [Fact]
    public void PortPair_HostOnly_IsInvalid()
    {
        var catalog = ServiceCatalogParser.Parse(Doc(
        [
            (SettingsKeys.ServiceImage("app"), "probe:dev"),
            (SettingsKeys.ServicePortHost("app", 0), "18080"),
        ]));

        catalog.Services.Should().BeEmpty("ports/0 has no container part");
        catalog.Invalid.Should().ContainSingle().Which.Reason.Should().Contain("port pair");
    }

    [Fact]
    public void Ports_HostOutOfRangeOrNonNumeric_IsInvalid()
    {
        foreach (var value in new[] { "0", "65536", "bad" })
        {
            var catalog = ServiceCatalogParser.Parse(Doc(
            [
                .. ValidService("app"),
                (SettingsKeys.ServicePortHost("app", 0), value),
            ]));
            catalog.Services.Should().BeEmpty($"host port '{value}' is invalid");
            catalog.Invalid.Should().ContainSingle().Which.Reason.Should().Contain(value);
        }
    }

    [Fact]
    public void ApiClient_OnlyBool_MissingIsFalse()
    {
        var defaultClient = ServiceCatalogParser.Parse(Doc([.. ValidService("app")]));
        defaultClient.Services.Should().ContainSingle().Which.ApiClient.Should().BeFalse();

        var bad = ServiceCatalogParser.Parse(Doc(
        [
            .. ValidService("app"),
            (SettingsKeys.ServiceApiClient("app"), "maybe"),
        ]));
        bad.Services.Should().BeEmpty();
        bad.Invalid.Should().ContainSingle().Which.Reason.Should().Contain("api-client");
    }

    [Fact]
    public void InvalidAndReservedNames_AreRejected()
    {
        foreach (var name in new[] { "App", "app_1", new string('a', 64), "etcd-seed", "etcd-node-00a3-7f3c9a21b4e60d58", "startup-panel", "datacluster-startup-panel" })
        {
            var catalog = ServiceCatalogParser.Parse(Doc(
            [
                (SettingsKeys.ServiceImage(name), "probe:dev"),
            ]));

            catalog.Services.Should().BeEmpty(name);
            catalog.Invalid.Should().ContainSingle().Which.Name.Should().Be(name);
            catalog.Invalid.Single().Reason.Should().BeOneOf(
                ["invalid service name (expected ^[a-z0-9][a-z0-9-]{0,62}$)", "service name is reserved"],
                name);
        }
    }

    [Fact]
    public void InvalidAndValid_DeclarationsAreIsolatedAndSorted()
    {
        var catalog = ServiceCatalogParser.Parse(Doc(
        [
            (SettingsKeys.ServiceImage("bad"), ""),
            .. ValidService("zeta"),
            .. ValidService("alpha"),
        ]));

        catalog.Services.Select(s => s.Name).Should().Equal("alpha", "zeta");
        catalog.Invalid.Select(i => i.Name).Should().Equal("bad");
    }

    [Fact]
    public void EmptyEnvValue_IsKept()
    {
        var catalog = ServiceCatalogParser.Parse(Doc(
        [
            .. ValidService("app"),
            (SettingsKeys.ServiceEnv("app", "EMPTY"), ""),
        ]));

        catalog.Services.Should().ContainSingle().Which.Env["EMPTY"].Should().BeEmpty();
    }
}
