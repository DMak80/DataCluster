using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Etcd;

// Разбор листов /etcd/nodes/<n>/{state,placed_on} и реестра /etcd/nodes/used/<name>
// (16 строчных hex <n>, CreatedRevision = ModRevision записи used).
public class EtcdNodesParserTests
{
    private static Kv KvOf(string key, string value, ulong modRevision = 1) => new(key, value, modRevision);

    [Fact]
    public void Parse_StateAndPlacedOn_BuildsOneNode()
    {
        // Arrange — оба листа одного узла <n>=7f3c9a21b4e60d58
        var kvs = new List<Kv>
        {
            KvOf("/etcd/nodes/7f3c9a21b4e60d58/state", "RUNNING"),
            KvOf("/etcd/nodes/7f3c9a21b4e60d58/placed_on", "host-a"),
        };

        // Act
        var nodes = EtcdNodesParser.Parse(kvs);

        // Assert — ровно один узел с обоими значениями
        nodes.Should().HaveCount(1);
        nodes[0].Should().Be(new EtcdNodesParser.ManagedNodeState("7f3c9a21b4e60d58", "RUNNING", "host-a"));
    }

    [Fact]
    public void Parse_TwoNodes_SortsByNodeId()
    {
        // Arrange — узлы подаются вперемешку
        var kvs = new List<Kv>
        {
            KvOf("/etcd/nodes/8f3c9a21b4e60d58/state", "RUNNING"),
            KvOf("/etcd/nodes/7f3c9a21b4e60d58/state", "EMPTY"),
        };

        // Act
        var nodes = EtcdNodesParser.Parse(kvs);

        // Assert — сортировка по NodeId независимо от порядка входа
        nodes.Select(n => n.NodeId).Should().Equal("7f3c9a21b4e60d58", "8f3c9a21b4e60d58");
        nodes[0].State.Should().Be("EMPTY");
        nodes[1].State.Should().Be("RUNNING");
    }

    [Fact]
    public void Parse_JsonQuotedValue_StripsQuotes()
    {
        // Arrange — значение как JSON-строка, с кавычками и пробелами
        var kvs = new List<Kv> { KvOf("/etcd/nodes/7f3c9a21b4e60d58/state", "\"RUNNING\"") };

        // Act
        var nodes = EtcdNodesParser.Parse(kvs);

        // Assert — кавычки сняты
        nodes.Single().State.Should().Be("RUNNING");
    }

    [Fact]
    public void Parse_BrokenNodeId_Ignored()
    {
        // Arrange — не 16-hex идентификатор узла
        var kvs = new List<Kv>
        {
            KvOf("/etcd/nodes/abc/state", "RUNNING"),
            KvOf("/etcd/nodes/7f3c9a21b4e60d58/state", "RUNNING"),
        };

        // Act
        var nodes = EtcdNodesParser.Parse(kvs);

        // Assert — битый ключ выброшен, валидный остался
        nodes.Should().ContainSingle();
        nodes[0].NodeId.Should().Be("7f3c9a21b4e60d58");
    }

    [Fact]
    public void Parse_ForeignKeyScheme_Ignored()
    {
        // Arrange — чужие ключи вне схемы /etcd/nodes/<n>/<leaf>, включая реестр used
        var kvs = new List<Kv>
        {
            KvOf("/etcd/config", "{}"),
            KvOf("/etcd/nodes", ""),
            KvOf("/etcd/nodes/7f3c9a21b4e60d58", "x"),
            KvOf("/etcd/nodes/7f3c9a21b4e60d58/state/extra", "x"),
            KvOf("/etcd/nodes/used/etcd-node-00a3-7f3c9a21b4e60d58", ""),
            KvOf("/other/nodes/7f3c9a21b4e60d58/state", "RUNNING"),
        };

        // Act
        var nodes = EtcdNodesParser.Parse(kvs);

        // Assert — ни один чужой ключ не породил узел
        nodes.Should().BeEmpty();
    }

    [Fact]
    public void Parse_UnknownLeaf_NoErrorAndNoData()
    {
        // Arrange — unknown-лист узла <n>=7f3c9a21b4e60d58 + запись реестра used
        var kvs = new List<Kv>
        {
            KvOf("/etcd/nodes/7f3c9a21b4e60d58/usage", "whatever"),
            KvOf("/etcd/nodes/used/etcd-node-00a3-7f3c9a21b4e60d58", "", 42),
        };

        // Act
        var nodes = EtcdNodesParser.Parse(kvs);
        var used = EtcdNodesParser.ParseUsed(kvs);

        // Assert — unknown-лист узла НЕ создаёт; ParseUsed возвращает имя и ModRevision
        nodes.Should().BeEmpty();
        used.Should().ContainSingle().Which.Should().Be(
            new EtcdNodesParser.UsedName("etcd-node-00a3-7f3c9a21b4e60d58", "7f3c9a21b4e60d58", 42));
    }
}
