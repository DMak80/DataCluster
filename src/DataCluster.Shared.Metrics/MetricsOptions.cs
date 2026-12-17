// Порт Puzzle-модуля Infrastructure.App.Metrics (документ pg вне скоупа; паттерн
// DataCluster.Shared.Core — порт с паттерна Puzzle, бывший AdminPanel.Infrastructure, унифицирован).
namespace DataCluster.Shared.Metrics;

// [Config]-опции модуля метрик: секция "<Service>:Metrics".
// Не sealed: сервисы расширяют опции (напр., KafkaWorkerMetricsOptions —
// CollectIntervalSec).
public class MetricsOptions
{
    /// <summary>false — модуль полностью выключен: ни MeterProvider, ни эндпоинта.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Путь scrape-эндпоинта Prometheus (по умолчанию /metrics).</summary>
    public string Path { get; set; } = "/metrics";
}
