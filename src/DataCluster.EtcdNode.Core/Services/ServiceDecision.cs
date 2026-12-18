using DataCluster.EtcdNode.Core.Etcd;
namespace DataCluster.EtcdNode.Core.Services;

/// <summary>Действие сопровождения сервиса (arch/etcdnode/processes/e-services.md §4).</summary>
public enum ServiceAction
{
    None,
    CreateStart,
    Start,
    Replace,
}

/// <summary>Решение по факту docker-инспекции. State — ABSENT/STOPPED/DRIFTED/
/// RUNNING; FAILED выражается отказом операции, отдельного решения не создаёт.</summary>
public sealed record ServiceDecision(ServiceAction Action, string State, string? Reason)
{
    public static ServiceDecision Decide(
        ServiceDeclaration declaration,
        string? expectedImageId,
        DockerContainerInspect? actual)
    {
        if (actual is null)
            return new(ServiceAction.CreateStart, "ABSENT", null);
        if (actual.Running != true)
            return new(ServiceAction.Start, "STOPPED", null);

        var reasons = new List<string>();
        if (!string.Equals(actual.ImageId, expectedImageId, StringComparison.Ordinal))
            reasons.Add("image-id");

        var actualPorts = actual.Ports
            .Select(p => (p.ContainerPort, p.HostPort))
            .ToHashSet();
        var expectedPorts = declaration.Ports
            .Select(p => (p.Container, p.Host))
            .ToHashSet();
        if (!actualPorts.SetEquals(expectedPorts))
            reasons.Add("ports");

        foreach (var (key, expectedValue) in declaration.Env)
        {
            var actualCount = actual.Env.Count(e => e == $"{key}={expectedValue}");
            if (actualCount != 1)
            {
                reasons.Add("env");
                break;
            }
        }

        return reasons.Count == 0
            ? new(ServiceAction.None, "RUNNING", null)
            : new(ServiceAction.Replace, "DRIFTED", string.Join(", ", reasons));
    }
}
