using System.Text.Json.Serialization;

using DataCluster.StartupPanel.Core.Docker;

namespace DataCluster.StartupPanel.Core;

/// <summary>Параметры старта из формы оператора (arch/startup-panel/03-startup-process.md):
/// сеть контура, N managed-узлов (1..7), режим TLS, docker-подключение
/// (<see cref="DockerSettings"/> — arch/startup-panel/02-api.md §2.1). Остальное —
/// фиксированные дефолты канона (<see cref="StartupDefaults"/>) и в форму не входят.</summary>
public sealed class StartupParameters
{
    /// <summary>Имя единой docker-сети контура (панель создаёт её сама).</summary>
    public string Network { get; set; } = "datacluster-contour";

    /// <summary>Число managed-узлов etcd-node-&lt;i&gt;-&lt;n&gt; (стартом контура: 1..7 —
    /// решение по N=0 «режим наблюдения»: он стартом не является).</summary>
    public int NodeCount { get; set; } = 3;

    /// <summary>Пароль панели: только память панели; открытое значение —
    /// settings.json ZIP; в логи и detail не пишется.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Пароль etcd (root) — задаёт оператор; только память панели;
    /// открытое значение — settings.json ZIP; в логи, detail и env не пишется
    /// (arch/startup-panel/02-api.md §2, 04-tls-zip.md §2).</summary>
    public string EtcdPassword { get; set; } = string.Empty;

    /// <summary>Режим TLS: генерация пакета панелью или импортированный ZIP.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public StartupTlsMode TlsMode { get; set; } = StartupTlsMode.Generate;

    /// <summary>Docker-подключение панели (endpoint/TLS/SSH —
    /// arch/startup-panel/02-api.md §2.1): им пользуются /api/check и весь прогон старта.</summary>
    public DockerSettings Docker { get; set; } = new();

    /// <summary>Валидация формы (arch/startup-panel/02-api.md §2):
    /// имя сети непустое, N 1..7, docker-подключение. Текст ошибки — для `detail`/HTTP 400.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Network))
            return "Имя сети контура не задано";
        if (NodeCount is < 1 or > 7)
            return "Число managed-узлов должно быть от 1 до 7";
        return Docker.Validate();
    }
}

/// <summary>Режим TLS пакета (arch/startup-panel/04-tls-zip.md).</summary>
public enum StartupTlsMode
{
    /// <summary>Пакет генерируется панелью при старте.</summary>
    Generate,

    /// <summary>Пакет импортирован ZIP-архивом (серты уже в памяти).</summary>
    Import,
}
