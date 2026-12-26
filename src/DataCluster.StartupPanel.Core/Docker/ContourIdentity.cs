using DataCluster.Shared.Core;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Идентификация запущенного контура панелью: идентификатор установки
/// `<i>` из имени managed-узла `etcd-node-<i>-<n>`, сеть и docker-подключение
/// прогона (arch/startup-panel/03-startup-process.md §6).</summary>
public sealed record ContourIdentity(
    string InstallationId,
    string Network,
    DockerSettings Docker);

/// <summary>Грамматика имени managed-узла
/// `^etcd-node-([0-9a-f]{4})-([0-9a-f]{16})$`
/// (arch/etcdnode/04-placement.md §2.1): второй сегмент — идентификатор
/// установки `<i>`, третий — случайный идентификатор ноды `<n>`.
/// Проверка `<i>` делегируется <see cref="ContourServiceName"/>.</summary>
public static class ManagedNodeName
{
    private const string NodePrefix = "etcd-node";
    private const int InstallationIdLength = 4;
    private const int NodeIdLength = 16;

    /// <summary>Извлечь `<i>` из одного имени контейнера (docker Names может
    /// иметь ведущий `/`).</summary>
    public static bool TryInstallationId(string? name, out string installationId)
    {
        installationId = string.Empty;
        if (string.IsNullOrEmpty(name))
            return false;

        var trimmed = name.TrimStart('/');
        var expectedLength = NodePrefix.Length + 1 + InstallationIdLength + 1 + NodeIdLength;
        if (trimmed.Length != expectedLength
            || trimmed[NodePrefix.Length + 1 + InstallationIdLength] != '-'
            || !trimmed[^NodeIdLength..].All(IsLowerHex))
            return false;

        // `etcd-node-<i>` — имя сервиса по правилу ContourServiceName.For;
        // <n> проверен выше как 16 строчных hex.
        return ContourServiceName.TryInstallationId(
            trimmed[..^(NodeIdLength + 1)], NodePrefix, out installationId);
    }

    /// <summary>Имя принадлежит контуру с данным `<i>`.</summary>
    public static bool Matches(string? name, string installationId)
        => TryInstallationId(name, out var id)
           && string.Equals(id, installationId, StringComparison.Ordinal);

    private static bool IsLowerHex(char c)
        => c is (>= '0' and <= '9') or (>= 'a' and <= 'f');
}
