using System.Globalization;
using System.Text.RegularExpressions;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Api.Operations;

// DTO S3-раздела панели: все ответные поля camelCase (arch/adminpanel/03-panels.md §2).
// Секреты и PKI в DTO не попадают: из secrets доступны только rootUser и accessKeys[].{name,policy}.

public sealed record S3PlacementDto(
    string? DockerHost,
    string? SwarmNode,
    IReadOnlyDictionary<string, string>? SwarmLabels);

public sealed record S3ResourcesDto(string? Cpu, double? MemGi, double? DiskGi);

public sealed record S3UsageDto(long UsedBytes, long TotalBytes, long UpdatedUnix);

public sealed record S3NodeDto(
    string Name,
    string State,
    string? PlacedOn,
    S3PlacementDto? Placement,
    S3ResourcesDto? Resources,
    S3UsageDto? Usage,
    bool Denied);

public sealed record S3AccessKeyMetaDto(string Name, string Policy);

public sealed record S3ReplicationLinkDto(string A, string B);

public sealed record S3ConnectivityDto(
    string State,
    long CheckedUnix,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Links,
    string? ProbeError);

public sealed record S3SyncPairDto(
    string From,
    string To,
    long Missing,
    long Extra,
    long? LagBytes,
    long? LagObjects);

public sealed record S3SyncDto(
    string State,
    long CheckedUnix,
    IReadOnlyList<S3SyncPairDto> Pairs,
    string? LastError);

public sealed record S3ClusterSummaryDto(
    string Name,
    string State,
    int NodesTotal,
    int NodesRunning,
    string? Endpoints,
    string? ConnectivityState,
    string? SyncState,
    bool EtcdBackup);

public sealed record S3ClusterDto(
    string Name,
    string State,
    string Platform,
    int NodesDeclared,
    bool EtcdBackup,
    string? RootUser,
    IReadOnlyList<S3AccessKeyMetaDto> AccessKeys,
    long CreatedUnix,
    string? Endpoints,
    IReadOnlyList<S3NodeDto> Nodes,
    IReadOnlyList<S3ReplicationLinkDto> Links,
    IReadOnlyList<string> Denylist,
    S3ConnectivityDto? Connectivity,
    S3SyncDto? Sync);

// Request-DTO панели (camelCase; snake_case используется только в телах воркера).
public sealed record CreateS3ClusterPanelRequest(
    string? Name,
    bool? EtcdBackup,
    IReadOnlyList<CreateS3InstancePanelRequest>? Instances);

public sealed record CreateS3InstancePanelRequest(
    string? Name,
    S3PlacementDto? Placement,
    S3ResourcesDto? Resources);

public sealed record AddS3NodePanelRequest(
    string? Name,
    S3PlacementDto? Placement,
    S3ResourcesDto? Resources);

public sealed record UpdateS3ResourcesPanelRequest(string? Cpu, double? MemGi, double? DiskGi);

public sealed record PutS3LinksPanelRequest(IReadOnlyList<S3ReplicationLinkDto>? Links);

/// <summary>Маппинг проекции S3 в ответные DTO панели и формирование тел запросов S3Worker.</summary>
public static partial class S3Dtos
{
    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$")]
    private static partial Regex NameRegex();

    public static S3ClusterSummaryDto ToSummary(S3ClusterInfo cluster)
        => new(
            cluster.Name,
            cluster.State,
            cluster.Nodes.Count,
            cluster.Nodes.Count(n => string.Equals(n.State, "RUNNING", StringComparison.Ordinal)),
            cluster.Endpoints,
            cluster.Connectivity?.State,
            cluster.Sync?.State,
            cluster.EtcdBackup);

    public static S3ClusterDto ToDetails(S3ClusterInfo cluster)
        => new(
            cluster.Name,
            cluster.State,
            cluster.Platform,
            cluster.NodesDeclared,
            cluster.EtcdBackup,
            cluster.RootUser,
            [.. cluster.AccessKeys.Select(k => new S3AccessKeyMetaDto(k.Name, k.Policy))],
            cluster.CreatedUnix,
            cluster.Endpoints,
            [.. cluster.Nodes.Select(ToNode)],
            [.. cluster.Links.Select(l => new S3ReplicationLinkDto(l.A, l.B))],
            cluster.Denylist,
            cluster.Connectivity is { } connectivity
                ? new S3ConnectivityDto(
                    connectivity.State, connectivity.CheckedUnix, connectivity.Links, connectivity.ProbeError)
                : null,
            cluster.Sync is { } sync
                ? new S3SyncDto(
                    sync.State, sync.CheckedUnix,
                    [.. sync.Pairs.Select(p => new S3SyncPairDto(
                        p.From, p.To, p.Missing, p.Extra, p.LagBytes, p.LagObjects))],
                    sync.LastError)
                : null);

    public static bool IsValidName(string? name)
        => name is not null && NameRegex().IsMatch(name);

    public static bool IsValidPlacement(S3PlacementDto? placement)
        => placement is not null
            && (!string.IsNullOrWhiteSpace(placement.DockerHost)
                || !string.IsNullOrWhiteSpace(placement.SwarmNode)
                || placement.SwarmLabels is { Count: > 0 });

    /// <summary>Тело POST /api/s3/clusters S3Worker: platform="owns3" добавляет панель.</summary>
    public static object CreateWorkerBody(CreateS3ClusterPanelRequest request)
    {
        var instances = request.Instances ?? [];
        var body = new Dictionary<string, object?>
        {
            ["name"] = request.Name,
            ["platform"] = "owns3",
            ["instances"] = instances.Select(ToInstanceBody).ToArray(),
        };
        if (request.EtcdBackup is { } backup)
            body["etcdBackup"] = backup;
        return body;
    }

    /// <summary>Тело POST /api/s3/clusters/{c}/nodes S3Worker.</summary>
    public static object AddNodeWorkerBody(AddS3NodePanelRequest request)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = request.Name,
            ["placement"] = ToPlacementBody(request.Placement),
        };
        if (request.Resources is { } resources)
            body["resources"] = ToResourcesBody(resources);
        return body;
    }

    /// <summary>Тело PUT /api/s3/clusters/{c}/nodes/{n}/resources S3Worker.</summary>
    public static object UpdateResourcesWorkerBody(UpdateS3ResourcesPanelRequest request)
    {
        var body = new Dictionary<string, object?>();
        if (request.Cpu is { Length: > 0 } cpu)
            body["cpu"] = cpu;
        if (FormatGi(request.MemGi) is { } mem)
            body["mem"] = mem;
        if (FormatGi(request.DiskGi) is { } disk)
            body["disk"] = disk;
        return body;
    }

    /// <summary>Тело PUT /api/s3/clusters/{c}/links S3Worker.</summary>
    public static object PutLinksWorkerBody(PutS3LinksPanelRequest request)
        => new Dictionary<string, object?>
        {
            ["links"] = (request.Links ?? []).Select(l => new Dictionary<string, object?>
            {
                ["a"] = l.A,
                ["b"] = l.B,
            }).ToArray(),
        };

    private static S3NodeDto ToNode(S3NodeInfo node)
        => new(
            node.Name,
            node.State,
            node.PlacedOn,
            node.Placement is { } placement
                ? new S3PlacementDto(placement.DockerHost, placement.SwarmNode, placement.SwarmLabels)
                : null,
            node.Resources is { } resources
                ? new S3ResourcesDto(resources.Cpu, ParseGi(resources.Mem), ParseGi(resources.Disk))
                : null,
            node.Usage is { } usage
                ? new S3UsageDto(usage.UsedBytes, usage.TotalBytes, usage.UpdatedUnix)
                : null,
            node.Denied);

    private static double? ParseGi(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        if (trimmed.EndsWith("Gi", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^2].Trim();
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    private static string? FormatGi(double? value)
        => value is { } number
            ? FormattableString.Invariant($"{number}Gi")
            : null;

    private static object ToInstanceBody(CreateS3InstancePanelRequest instance)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = instance.Name,
            ["placement"] = ToPlacementBody(instance.Placement),
        };
        if (instance.Resources is { } resources)
            body["resources"] = ToResourcesBody(resources);
        return body;
    }

    private static object ToPlacementBody(S3PlacementDto? placement)
    {
        var body = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(placement?.DockerHost))
            body["docker_host"] = placement.DockerHost;
        if (!string.IsNullOrWhiteSpace(placement?.SwarmNode))
            body["swarm_node"] = placement.SwarmNode;
        if (placement?.SwarmLabels is { Count: > 0 })
            body["swarm_labels"] = placement.SwarmLabels;
        return body;
    }

    private static object ToResourcesBody(S3ResourcesDto resources)
    {
        var body = new Dictionary<string, object?>();
        if (resources.Cpu is { Length: > 0 } cpu)
            body["cpu"] = cpu;
        if (FormatGi(resources.MemGi) is { } mem)
            body["mem"] = mem;
        if (FormatGi(resources.DiskGi) is { } disk)
            body["disk"] = disk;
        return body;
    }
}
