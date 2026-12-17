namespace DataCluster.EtcdNode.Core;

/// <summary>Circuit-breaker отказавших машин etcd-backup кластера
/// (arch/etcdnode/02-snapshots.md §4, §6):
/// отказ цели исключает её из перебора на окно 45 с, любой ответ машины
/// (включая нормальное «объекта нет») снимает исключение сразу. Состояние
/// ЭФЕМЕРНО (память процесса) и значимым состоянием цикла не является —
/// носитель возобновляемости — ключи домена и объекты в S3
/// (arch/etcdnode/00-etcd-contract.md §2). Инстанс ОДИН на процесс агента:
/// окно переживает попытки выгрузки.</summary>
public sealed class EtcdS3NodeBreaker(TimeProvider clock, TimeSpan? window = null)
{
    /// <summary>Окно исключения отказавшей машины — число канона
    /// (arch/etcdnode/02-snapshots.md §4), не параметр настройки.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(45);

    private readonly TimeSpan _window = window ?? DefaultWindow;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (DateTimeOffset Until, string Error)> _broken =
        new(StringComparer.Ordinal);

    /// <summary>Машина исключена из перебора прямо сейчас: true + причина
    /// последнего отказа (она же исходная ошибка в тексте исчерпания целей).</summary>
    public bool IsExcluded(string endpoint, out string error)
    {
        lock (_gate)
        {
            if (_broken.TryGetValue(endpoint, out var broken) && broken.Until > clock.GetUtcNow())
            {
                error = broken.Error;
                return true;
            }

            error = "";
            return false;
        }
    }

    /// <summary>Отказ машины: окно отсчитывается от момента отказа.</summary>
    public void MarkFailed(string endpoint, string error)
    {
        lock (_gate)
            _broken[endpoint] = (clock.GetUtcNow() + _window, error);
    }

    /// <summary>Любой ответ машины — записи об отказе нет (снятие исключения).</summary>
    public void MarkSucceeded(string endpoint)
    {
        lock (_gate)
            _broken.Remove(endpoint);
    }
}
