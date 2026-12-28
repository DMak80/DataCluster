using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Резолв placement-селектора (arch/s3worker/01-placement.md §3,
// arch/s3-clusters/04-placement.md §1–§3): конъюнкция атрибутов хоста,
// least-loaded по числу занятых портов, tie-break по имени Ordinal,
// ноль кандидатов — transient-фейл фазы (ретрай тиком).
public sealed class PlacementResolver
{
    private readonly S3WorkerDockerOptions _options;
    private readonly DockerNodeGateway _gateway;

    public PlacementResolver(S3WorkerDockerOptions options, DockerNodeGateway gateway)
    {
        _options = options;
        _gateway = gateway;
    }

    public async ValueTask<Result<string>> ResolveAsync(
        PlacementSelector? selector, CancellationToken ct)
    {
        var effective = _gateway.EffectiveOptions();
        var candidates = effective.Hosts
            .Where(host => Matches(selector, host))
            .Select(host => host.Name)
            .ToArray();
        if (candidates.Length == 0)
            return new ApplicationException("no placement candidates");

        string? best = null;
        var bestLoad = int.MaxValue;
        foreach (var host in candidates)
        {
            var load = await _gateway.BusyPortsAsync(host, ct);
            if (!load.IsSuccess)
                return load.Error!;
            if (best is null || load.Value < bestLoad
                || (load.Value == bestLoad && string.CompareOrdinal(host, best) < 0))
            {
                best = host;
                bestLoad = load.Value;
            }
        }

        return best!;
    }

    // Plain-контур: единственный атрибут хоста — docker_host из Hosts[].Name;
    // swarm-атрибуты в Plain не поддерживаются (конъюнкция даёт ноль кандидатов).
    private static bool Matches(PlacementSelector? selector, S3WorkerDockerHost host)
    {
        if (selector is null)
            return true;
        if (selector.SwarmNode is not null || selector.SwarmLabels is not null)
            return false;
        return selector.DockerHost is null
               || string.Equals(selector.DockerHost, host.Name, StringComparison.Ordinal);
    }
}
