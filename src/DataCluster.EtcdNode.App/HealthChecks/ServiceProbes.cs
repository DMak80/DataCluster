using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.HealthChecks;

/// <summary>
/// Активные пробы внешних зависимостей для /healthz (arch/etcdnode/08-operability.md §4):
/// etcd-reachable (range по всем endpoints) и docker-hosts (ping каждого хоста
/// plain-таблицы / manager swarm). Пробы с коротким таймаутом — health не висит.
/// Docker-цели и фабрика движков — из ТЕКУЩЕГО снапшота настроек
/// (arch/etcdnode/04-placement.md §2): live-изменение /settings/docker**
/// применяется к пробам при следующем проходе (фабрика и клиенты
/// пересобираются по сигнатуре docker-настроек, как SettingsAwareEtcdNodeDriver).
/// </summary>
public sealed class ServiceProbes(
    IEtcdGateway etcd,
    EtcdNodeOptionsProvider provider,
    ILoggerFactory loggerFactory)
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    private readonly ILogger<DockerEngineFactory> _factoryLogger =
        loggerFactory.CreateLogger<DockerEngineFactory>();
    private readonly object _sync = new();
    private readonly Dictionary<string, IDockerEngine> _engines = []; // кэш клиентов
    private DockerEngineFactory? _factory;
    private string _signature = "";

    /// <summary>etcd жив: хотя бы один endpoint отвечает на range по /etcd/.
    /// Catch-all: сетевое исключение — тоже Failed-результат, чек получает
    /// структуру, а не исключение (DNS-флейп не роняет health).</summary>
    public async Task<Result> EtcdReachableAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);

        try
        {
            var range = await etcd.RangeAsync(EtcdDomainKeys.LocalEndpoint, "/etcd/", timeout.Token);
            return range.IsSuccess
                ? Result.Success()
                : Result.Failed(new ApplicationException("EtcdNode local etcd endpoint is not reachable", range.Error));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // остановка самого запроса health-чека — не «etcd молчит»
        }
        catch (Exception ex)
        {
            return Result.Failed(new ApplicationException($"etcd probe: {ex.Message}", ex));
        }
    }

    /// <summary>docker-хосты: ping каждого (plain: таблица Hosts; swarm: manager).</summary>
    public async Task<IReadOnlyDictionary<string, Result>> PingDockerHostsAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);

        var docker = provider.Current.Docker;
        var targets = string.Equals(docker.Mode, "Swarm", StringComparison.OrdinalIgnoreCase)
            ? docker.SwarmManager is { Length: > 0 } manager
                ? [("swarm-manager", manager)]
                : []
            : docker.Hosts.Select(h => (h.Name, h.Endpoint)).ToArray();

        var results = new Dictionary<string, Result>();
        try
        {
            foreach (var (name, endpoint) in targets)
                results[name] = await PingAsync(name, endpoint, timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Catch-all: непредвиденный отказ вне per-host-вызовов — структура, не бросок.
            results["all"] = Result.Failed(new ApplicationException($"docker probe: {ex.Message}", ex));
        }

        return results;
    }

    // Фабрика из текущего снапшота: пересобирается при смене сигнатуры
    // docker-настроек; клиенты прежних настроек сбрасываются.
    private DockerEngineFactory Factory
    {
        get
        {
            lock (_sync)
            {
                var docker = provider.Current.Docker;
                var signature = Signature(docker);
                if (_factory is null || !string.Equals(signature, _signature, StringComparison.Ordinal))
                {
                    _factory = new DockerEngineFactory(
                        docker.Tls, docker.Ssh, _factoryLogger, loggerFactory);
                    _engines.Clear();
                    _signature = signature;
                }

                return _factory;
            }
        }
    }

    // Сигнатура docker-конфигурации: всё, от чего зависят фабрика и клиенты.
    private static string Signature(DockerOptions d) => string.Join("|",
        d.Mode,
        d.SwarmManager ?? "",
        string.Join(";", d.Hosts.Select(h => $"{h.Name}={h.Endpoint}")),
        d.Tls?.CaPem ?? d.Tls?.CaPath ?? "",
        d.Tls?.ClientCertPem ?? d.Tls?.ClientCertPath ?? "",
        d.Tls?.ClientKeyPem ?? d.Tls?.ClientKeyPath ?? "",
        d.Ssh?.KeyPem ?? d.Ssh?.KeyPath ?? "",
        d.Ssh?.FingerprintSha256 ?? "");

    private async Task<Result> PingAsync(string name, string endpoint, CancellationToken ct)
    {
        try
        {
            IDockerEngine engine;
            lock (_sync)
            {
                if (!_engines.TryGetValue(name, out engine!))
                {
                    engine = Factory.Create(endpoint);
                    _engines[name] = engine;
                }
            }

            return await engine.PingAsync(ct);
        }
        catch (Exception e)
        {
            return Result.Failed(new ApplicationException($"docker {name}: {e.Message}", e));
        }
    }
}
