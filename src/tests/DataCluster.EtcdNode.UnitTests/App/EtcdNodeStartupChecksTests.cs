using DataCluster.EtcdNode.App;

namespace DataCluster.EtcdNode.UnitTests.App;

// Fail-fast валидации старта — чистые предикаты EtcdNodeStartupChecks:
// для каждого — валидная конфигурация → true и граничные негативы
// (EtcdNodeEnv.Load применяет их fail-fast).
public class EtcdNodeStartupChecksTests
{
    // Валидный объект собираем мутацией известных свойств: валидны дефолтные
    // Mode/Thresholds/Snapshots-интервалы; сеть контура (обязательный ключ
    // поставки) и значимое задаём явно.
    private static EtcdNodeOptions Valid()
    {
        var o = new EtcdNodeOptions
        {
            Role = EtcdNodeRole.External,
            NodeName = "etcd1",
        };

        // plain-топология: один docker-хост, порт-диапазон и образ заданы
        o.Docker.Hosts = [new DockerHostOptions { Name = "local", Endpoint = "unix:///var/run/docker.sock" }];
        o.Docker.Network = "contour-net";
        o.Docker.PortRange.From = 23000;
        o.Docker.PortRange.To = 23999;
        o.Docker.Images.EtcdNode = "datacluster/etcdnode:dev";

        // API достижим клиентами по https
        o.Api.AdvertiseUrl = "https://localhost:8080";

        return o;
    }

    [Fact]
    public void NodeName_Valid_True_Empty_False()
    {
        var valid = Valid();
        var empty = Valid();
        empty.NodeName = "";

        EtcdNodeStartupChecks.NodeName(valid).Should().BeTrue();
        EtcdNodeStartupChecks.NodeName(empty).Should().BeFalse();
    }

    [Theory]
    [InlineData("https://localhost:8080", false, true)]
    [InlineData("http://localhost:8080", false, false)]
    public void AdvertiseUrl_Https_OrInsecureFlag(string url, bool allowInsecure, bool expected)
    {
        // Arrange
        var o = Valid();
        o.Api.AdvertiseUrl = url;
        o.Api.Tls.AllowInsecureHttp = allowInsecure;

        // Assert — plain http разрешён только с AllowInsecureHttp
        EtcdNodeStartupChecks.AdvertiseUrl(o).Should().Be(expected);
    }

    [Fact]
    public void DockerTopology_Plain_RequiresSingleHostAndNetwork()
    {
        // Arrange — валидная конфигурация (Plain, один хост, сеть)
        var valid = Valid();

        // Arrange — Plain без хостов
        var noHosts = Valid();
        noHosts.Docker.Hosts = [];

        // Arrange — Plain с двумя хостами
        var twoHosts = Valid();
        twoHosts.Docker.Hosts =
        [
            new DockerHostOptions { Name = "local", Endpoint = "unix:///var/run/docker.sock" },
            new DockerHostOptions { Name = "remote", Endpoint = "tcp://remote:2375" },
        ];

        // Arrange — Plain без сети
        var noNetwork = Valid();
        noNetwork.Docker.Network = "";

        // Assert
        EtcdNodeStartupChecks.DockerTopology(valid).Should().BeTrue();
        EtcdNodeStartupChecks.DockerTopology(noHosts).Should().BeFalse();
        EtcdNodeStartupChecks.DockerTopology(twoHosts).Should().BeFalse();
        EtcdNodeStartupChecks.DockerTopology(noNetwork).Should().BeFalse();
    }

    [Fact]
    public void DockerTopology_Swarm_RequiresManager()
    {
        // Arrange — Swarm без manager
        var o = Valid();
        o.Docker.Mode = "Swarm";
        o.Docker.SwarmManager = null;

        // Assert
        EtcdNodeStartupChecks.DockerTopology(o).Should().BeFalse();

        // с manager — валидно
        o.Docker.SwarmManager = "tcp://mgr:2376";
        EtcdNodeStartupChecks.DockerTopology(o).Should().BeTrue();
    }

    [Fact]
    public void Thresholds_NodeBootSec_AtOrBelowCeiling()
    {
        // Arrange — дефолтные пороги (NodeBootSec=100)
        var valid = Valid();

        // Arrange — бюджет готовности выше потолка
        var over = Valid();
        over.Thresholds.NodeBootSec = 101;

        // Assert — NodeBootSec ≤ 100
        EtcdNodeStartupChecks.Thresholds(valid).Should().BeTrue();
        EtcdNodeStartupChecks.Thresholds(over).Should().BeFalse();
    }

    [Theory]
    [InlineData(23000, 23999, true)]
    [InlineData(23999, 23999, false)]
    [InlineData(24000, 23999, false)]
    public void PortRange_FromLessThanTo(int from, int to, bool expected)
    {
        // Arrange
        var o = Valid();
        o.Docker.PortRange.From = from;
        o.Docker.PortRange.To = to;

        // Assert — From ≥ To недопустим
        EtcdNodeStartupChecks.PortRange(o).Should().Be(expected);
    }

    [Fact]
    public void NodeSnapshot_PositiveRetentionAndInterval()
    {
        // Arrange — валидные ретеншн и интервалы (дефолты)
        var valid = Valid();

        // Arrange — нулевая объектная ретеншн
        var noRetention = Valid();
        noRetention.Snapshots.RetentionObjects = 0;

        // Arrange — нулевой интервал снапшотов
        var noInterval = Valid();
        noInterval.Snapshots.IntervalMin = 0;

        // Assert
        EtcdNodeStartupChecks.NodeSnapshot(valid).Should().BeTrue();
        EtcdNodeStartupChecks.NodeSnapshot(noRetention).Should().BeFalse();
        EtcdNodeStartupChecks.NodeSnapshot(noInterval).Should().BeFalse();
    }
}
