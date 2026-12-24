using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Services;

/// <summary>Транспорт e-services: union docker-фактов контейнера и ID образа
/// (arch/etcdnode/processes/e-services.md §5). Настройки-зависимый транспорт
/// строит App.</summary>
public interface IManagedServiceDocker :
    DataCluster.Shared.Docker.IDockerEngine,
    DataCluster.Shared.Docker.IDockerImageInspector
{
}

/// <summary>Лидерский процесс e-services (arch/etcdnode/processes/e-services.md):
/// доводит контейнеры валидных деклараций до канонической docker-спеки.
/// Отказ одного сервиса не прерывает остальные; любого inspect-отказа, кроме
/// HTTP 404, достаточно для FAILED без create/start/remove.</summary>
public sealed class ManagedServiceProcess(
    IManagedServiceDocker docker,
    Func<ServiceCatalog> services,
    Func<string> network,
    Func<string> dockerMode,
    IEtcdGateway etcd,
    string[] endpoints,
    ILogger<ManagedServiceProcess> logger)
{
    private readonly ServiceClientEnvReader _clientEnv = new(etcd, endpoints, logger);

    public async Task<Result> TickAsync(CancellationToken ct)
    {
        var mode = dockerMode();
        if (!string.Equals(mode, "Plain", StringComparison.Ordinal))
        {
            logger.LogWarning("e-services requires Plain docker: mode={Mode}", mode);
            return Result.Success();
        }

        var networkName = network();
        if (string.IsNullOrWhiteSpace(networkName))
        {
            var error = new InvalidOperationException("managed service network is not configured");
            logger.LogWarning("e-services failed: {Message}", error.Message);
            return Result.Failed(error);
        }

        var catalog = services();
        var failed = false;
        foreach (var declaration in catalog.Services)
        {
            try
            {
                failed |= !await ProcessServiceAsync(declaration, networkName, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(
                    "service={Name} operation=service-tick reason={Message}", declaration.Name, e.Message);
                failed = true;
            }
        }

        return failed ? Result.Failed(new ApplicationException("one or more managed services failed")) : Result.Success();
    }

    private async Task<bool> ProcessServiceAsync(
        ServiceDeclaration declaration, string networkName, CancellationToken ct)
    {
        var inspect = await docker.InspectContainerAsync(declaration.Name, ct);
        DockerContainerInspect? actual;
        if (!inspect.IsSuccess)
        {
            if (inspect.Error is not DockerHttpException { StatusCode: 404 })
            {
                return ServiceFailed(
                    declaration.Name, "container-inspect", inspect.Error!, createStartRemove: false);
            }

            logger.LogInformation("service={Name} state=ABSENT", declaration.Name);
            actual = null;
        }
        else
        {
            actual = inspect.Value;
        }

        var imageId = await docker.GetImageIdAsync(declaration.Image, ct);
        if (!imageId.IsSuccess)
        {
            return ServiceFailed(
                declaration.Name, "image-inspect", imageId.Error!, createStartRemove: false);
        }

        if (imageId.Value is null)
        {
            return ServiceFailed(
                declaration.Name, "image-inspect",
                new ApplicationException($"image {declaration.Image} is missing"),
                createStartRemove: false);
        }

        var injectedEnv = await _clientEnv.ReadAsync(declaration, ct);
        var decision = ServiceDecision.Decide(declaration, imageId.Value, actual, injectedEnv);
        switch (decision.Action)
        {
            case ServiceAction.None:
                return true;
            case ServiceAction.Start:
                return await ApplyAsync(declaration, "start", ct, async _ => await docker.StartContainerAsync(declaration.Name, ct));
            case ServiceAction.CreateStart:
                return await ApplyAsync(declaration, "create", ct, async _ =>
                {
                    var created = await docker.CreateContainerAsync(Spec(declaration, networkName, injectedEnv), declaration.Name, ct);
                    if (!created.IsSuccess)
                        return created;
                    return await docker.StartContainerAsync(declaration.Name, ct);
                });
            case ServiceAction.Replace:
                return await ApplyAsync(declaration, "replace", ct, async _ =>
                {
                    var removed = await docker.RemoveContainerAsync(declaration.Name, force: true, ct);
                    if (!removed.IsSuccess)
                        return removed;
                    var created = await docker.CreateContainerAsync(Spec(declaration, networkName, injectedEnv), declaration.Name, ct);
                    if (!created.IsSuccess)
                        return created;
                    return await docker.StartContainerAsync(declaration.Name, ct);
                });
            default:
                throw new InvalidOperationException($"unexpected service action {decision.Action}");
        }
    }

    private bool ServiceFailed(string name, string operation, Exception error, bool createStartRemove)
    {
        logger.LogWarning("service={Name} operation={Operation} reason={Message}", name, operation, error.Message);
        return createStartRemove;
    }

    private async Task<bool> ApplyAsync(
        ServiceDeclaration declaration,
        string operation,
        CancellationToken ct,
        Func<CancellationToken, Task<Result>> action)
    {
        var result = await action(ct);
        if (result.IsSuccess)
            return true;

        logger.LogWarning(
            "service={Name} operation={Operation} reason={Message}", declaration.Name, operation, result.Error!.Message);
        return false;
    }

    private static ContainerSpec Spec(
        ServiceDeclaration declaration,
        string networkName,
        IReadOnlyDictionary<string, string> injectedEnv)
    {
        var env = new Dictionary<string, string>(declaration.Env, StringComparer.Ordinal);
        foreach (var (key, value) in injectedEnv)
            env[key] = value;
        return new(
            declaration.Image,
            [.. declaration.Ports.Select(p => new PortMap(p.Container, p.Host))],
            declaration.Name,
            Env: env,
            Network: networkName,
            NetworkAliases: [declaration.Name],
            RestartPolicy: "unless-stopped");
    }
}
