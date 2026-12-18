using System.Text.Json.Serialization;

namespace DataCluster.StartupPanel.Core;

/// <summary>Параметры старта из формы оператора (arch/startup-panel/03-startup-process.md):
/// сеть контура, N managed-узлов (1..7), режим TLS. Остальное — фиксированные
/// дефолты канона (<see cref="StartupDefaults"/>) и в форму не входят.</summary>
public sealed class StartupParameters
{
    /// <summary>Имя единой docker-сети контура (панель создаёт её сама).</summary>
    public string Network { get; set; } = "datacluster-contour";

    /// <summary>Число managed-узлов etcd-node-&lt;k&gt; (стартом контура: 1..7 —
    /// решение по N=0 «режим наблюдения»: он стартом не является).</summary>
    public int NodeCount { get; set; } = 3;

    /// <summary>Режим TLS: генерация пакета панелью или импортированный ZIP.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public StartupTlsMode TlsMode { get; set; } = StartupTlsMode.Generate;

    /// <summary>Валидация формы (arch/startup-panel/02-api.md §2):
    /// имя сети непустое, N 1..7. Текст ошибки — для `detail`/HTTP 400.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Network))
            return "Имя сети контура не задано";
        if (NodeCount is < 1 or > 7)
            return "Число managed-узлов должно быть от 1 до 7";
        return null;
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
