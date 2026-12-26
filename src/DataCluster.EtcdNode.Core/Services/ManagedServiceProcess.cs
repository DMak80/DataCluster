using System.Globalization;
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
    ILogger<ManagedServiceProcess> logger,
    Func<ushort?> installationId)
{
    private readonly ServiceClientEnvReader _clientEnv = new(etcd, endpoints, logger);

    public async Task<Result> TickAsync(CancellationToken ct)
    {
        if (installationId() is not { } installation)
        {
            logger.LogWarning("e-services failed: installationId is not configured");
            return Result.Failed(new InvalidOperationException("installationId is not configured"));
        }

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
                var runtimeName = ContourServiceName.For(declaration.Name, installation);
                failed |= !await ProcessServiceAsync(declaration, runtimeName, networkName, ct);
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
        ServiceDeclaration declaration, string runtimeName, string networkName, CancellationToken ct)
    {
        // Seed объявляет базовые ключи adminpanel на bootstrap, но эндпоинты
        // API становятся известны только после доводки состава (00-etcd-contract.md §6.1).
        // До этого контейнер не создаётся — иначе он сразу пересоздался бы по дрифту env.
        if (string.Equals(declaration.Name, ServiceClientEnv.AdminPanelName, StringComparison.Ordinal)
            && !declaration.Env.Keys.Any(k =>
                k.StartsWith("ADMINPANEL_API__ENDPOINTS__", StringComparison.Ordinal)))
        {
            logger.LogInformation(
                "service={Name} state=WAITING_CONFIG reason=endpoints-not-declared", declaration.Name);
            return true;
        }

        var inspect = await docker.InspectContainerAsync(runtimeName, ct);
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
        var applied = decision.Action switch
        {
            ServiceAction.None => true,
            ServiceAction.Start => await ApplyAsync(declaration, "start", ct,
                async _ => await docker.StartContainerAsync(runtimeName, ct)),
            ServiceAction.CreateStart => await ApplyAsync(declaration, "create", ct, async _ =>
            {
                var created = await docker.CreateContainerAsync(Spec(declaration, runtimeName, networkName, injectedEnv), runtimeName, ct);
                if (!created.IsSuccess)
                    return created;
                return await docker.StartContainerAsync(runtimeName, ct);
            }),
            ServiceAction.Replace => await ApplyAsync(declaration, "replace", ct, async _ =>
            {
                var removed = await docker.RemoveContainerAsync(runtimeName, force: true, ct);
                if (!removed.IsSuccess)
                    return removed;
                var created = await docker.CreateContainerAsync(Spec(declaration, runtimeName, networkName, injectedEnv), runtimeName, ct);
                if (!created.IsSuccess)
                    return created;
                return await docker.StartContainerAsync(runtimeName, ct);
            }),
            _ => throw new InvalidOperationException($"unexpected service action {decision.Action}"),
        };
        if (!applied)
            return false;

        return await CaptureDynamicHostPortAsync(declaration, runtimeName, ct);
    }

    private async Task<bool> CaptureDynamicHostPortAsync(
        ServiceDeclaration declaration, string runtimeName, CancellationToken ct)
    {
        for (var i = 0; i < declaration.Ports.Count; i++)
        {
            if (declaration.Ports[i].Host is not null)
                continue;
            var inspect = await docker.InspectContainerAsync(runtimeName, ct);
            if (!inspect.IsSuccess)
            {
                logger.LogWarning("service={Name} operation=host-port-inspect reason={Message}",
                    declaration.Name, inspect.Error!.Message);
                continue;
            }
            var actualPort = inspect.Value.Ports.FirstOrDefault(
                p => p.ContainerPort == declaration.Ports[i].Container && p.HostPort is > 0 and <= 65535);
            if (actualPort is null)
            {
                logger.LogWarning("service={Name} operation=host-port-inspect reason={Message}",
                    declaration.Name, "actual host port is missing");
                continue;
            }
            var values = new Dictionary<string, string>
            {
                [SettingsKeys.ServicePortHost(declaration.Name, i)] =
                    actualPort.HostPort.ToString(CultureInfo.InvariantCulture),
            };
            var written = Result<int>.Failed(new InvalidOperationException("etcd endpoints are not set"));
            foreach (var endpoint in endpoints)
            {
                written = await SettingsStore.WriteMissingAsync(etcd, endpoint, values, ct);
                if (written.IsSuccess)
                    break;
            }
            if (!written.IsSuccess)
                logger.LogWarning("service={Name} operation=host-port-write reason={Message}",
                    declaration.Name, written.Error!.Message);
        }
        return true;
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
        string runtimeName,
        string networkName,
        IReadOnlyDictionary<string, string> injectedEnv)
    {
        var env = new Dictionary<string, string>(declaration.Env, StringComparer.Ordinal);
        foreach (var (key, value) in injectedEnv)
            env[key] = value;
        return new(
            declaration.Image,
            [.. declaration.Ports.Select(p => new PortMap(p.Container, p.Host ?? 0))],
            runtimeName,
            Env: env,
            Network: networkName,
            NetworkAliases: [runtimeName],
            RestartPolicy: "unless-stopped");
    }
}
