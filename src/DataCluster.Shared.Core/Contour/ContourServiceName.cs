using System.Globalization;
using System.Text.RegularExpressions;

namespace DataCluster.Shared.Core;

/// <summary>Единственное правило runtime-имени контейнера управляемого сервиса
/// контура: <c>&lt;serviceType&gt;-&lt;i&gt;</c>, где <c>&lt;i&gt;</c> —
/// идентификатор установки из <c>/settings/etcdnode/installationId</c>
/// (4 строчных hex). Логический тип сервиса <c>serviceType</c> сохраняется в
/// ключах etcd, секциях API, env-префиксах и CN сертов
/// (arch/etcdnode/processes/e-services.md §3).</summary>
public static class ContourServiceName
{
    public static string For(string serviceType, string installationId)
        => $"{serviceType}-{installationId}";

    public static string For(string serviceType, ushort installationId)
        => $"{serviceType}-{installationId.ToString("x4", CultureInfo.InvariantCulture)}";

    /// <summary>Извлечь <c>&lt;i&gt;</c> из docker-имени контейнера сервиса
    /// заданного логического типа (docker Names может иметь ведущий <c>/</c>).</summary>
    public static bool TryInstallationId(string? name, string serviceType, out string installationId)
    {
        installationId = string.Empty;
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(serviceType))
            return false;

        var pattern = $@"^{Regex.Escape(serviceType)}-([0-9a-f]{{4}})$";
        var match = Regex.Match(name.TrimStart('/'), pattern, RegexOptions.CultureInvariant);
        if (!match.Success)
            return false;

        installationId = match.Groups[1].Value;
        return true;
    }
}
