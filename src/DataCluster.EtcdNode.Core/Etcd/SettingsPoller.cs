using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Etcd;

/// <summary>Поллинг-наблюдатель /settings/** (arch/etcdnode/01-agent.md §3):
/// watch-стрима у gateway агента нет — периодическое чтение префикса с
/// интервалом ScanIntervalSec (новых бюджетов не вводится). Обновление
/// принимается атомарно: прочитан весь префикшн → провалидирован и применён
/// делегатом apply (невалидный набор apply отвергает — прежний снапшот
/// жив); отказ чтения etcd — прежний снапшот сохраняется.</summary>
public sealed class SettingsPoller(
    IEtcdGateway gateway,
    string endpoint,
    TimeSpan interval,
    Func<SettingsDocument, bool> apply,
    ILogger? logger = null,
    Func<TimeSpan>? intervalProvider = null)
{
    /// <summary>Число принятых (применённых) снапшотов за жизнь поллера.</summary>
    public int AppliedCount { get; private set; }

    /// <summary>Один проход: чтение префикса → apply. false — префикс не
    /// прочитан (etcd недоступен) или набор отвергнут валидацией.</summary>
    public async Task<bool> PollOnceAsync(CancellationToken ct)
    {
        var range = await gateway.RangeAsync(endpoint, SettingsKeys.Prefix, ct);
        if (!range.IsSuccess)
        {
            logger?.LogDebug("settings poll: etcd range failed: {Message}", range.Error?.Message);
            return false;
        }

        var doc = SettingsDocument.From(range.Value);
        if (apply(doc))
        {
            AppliedCount++;
            return true;
        }

        logger?.LogWarning("settings poll: invalid settings snapshot rejected — previous snapshot kept");
        return false;
    }

    /// <summary>Цикл поллинга до отмены (интервал — ScanIntervalSec;
    /// intervalProvider перечитывает интервал из live-снапшота на каждом
    /// тике — 01-agent.md §3).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // Отказ прохода не роняет поллер: прежний снапшот жив, повтор
                // следующим интервалом (arch/etcdnode/01-agent.md §3).
                logger?.LogWarning(e, "settings poll tick failed: {Message}", e.Message);
            }

            await Task.Delay(intervalProvider?.Invoke() ?? interval, ct);
        }
    }
}
