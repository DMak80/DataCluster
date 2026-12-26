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
        DockerContainerInspect? actual,
        IReadOnlyDictionary<string, string>? injectedEnv = null)
    {
        if (actual is null)
            return new(ServiceAction.CreateStart, "ABSENT", null);
        if (actual.Running != true)
            return new(ServiceAction.Start, "STOPPED", null);

        var reasons = new List<string>();
        if (!string.Equals(actual.ImageId, expectedImageId, StringComparison.Ordinal))
            reasons.Add("image-id");

        var actualPorts = actual.Ports;
        var portMatches = declaration.Ports.Count == actualPorts.Length
            && declaration.Ports.Select(p => p.Container).Distinct().Count() == declaration.Ports.Count
            && declaration.Ports.All(p =>
            {
                var forContainer = actualPorts.Where(a => a.ContainerPort == p.Container).ToArray();
                return forContainer.Length == 1
                    && forContainer[0].HostPort > 0
                    && (p.Host is null || forContainer[0].HostPort == p.Host);
            });
        if (!portMatches)
            reasons.Add("ports");

        var injected = injectedEnv ?? new Dictionary<string, string>();
        foreach (var (key, expectedValue) in declaration.Env)
        {
            if (injected.ContainsKey(key))
                continue; // инжектированное значение перекрывает декларацию
            var actualCount = actual.Env.Count(e => e == $"{key}={expectedValue}");
            if (actualCount != 1)
            {
                reasons.Add("env");
                break;
            }
        }
        foreach (var (key, expectedValue) in injected)
        {
            var actualCount = actual.Env.Count(e => e == $"{key}={expectedValue}");
            if (actualCount != 1)
            {
                reasons.Add("injected-env");
                break;
            }
        }

        return reasons.Count == 0
            ? new(ServiceAction.None, "RUNNING", null)
            : new(ServiceAction.Replace, "DRIFTED", string.Join(", ", reasons));
    }
}
