using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging;

namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>Проверка пароля единственного админа; хэш и сеть — только из etcd.</summary>
public interface IAdminAuthenticator
{
    bool Authenticate(string? password);
}

/// <summary>
/// Fail-closed-проверка пароля (arch/adminpanel/01-architecture.md §4):
/// отсутствие/битый хэш или отсутствие сети — вход невозможен.
/// </summary>
public sealed class AdminAuthenticator(
    PanelSettingsStore settings,
    ILogger<AdminAuthenticator> logger) : IAdminAuthenticator
{
    public bool Authenticate(string? password)
    {
        var current = settings.Current;
        if (current is null)
        {
            logger.LogWarning("AdminPanel auth settings are not loaded yet — login is rejected (fail-closed)");
            return false;
        }

        if (!current.NetworkValid || !current.PasswordHashValid)
        {
            logger.LogWarning("AdminPanel auth hash or network is missing/invalid — login is rejected (fail-closed)");
            return false;
        }

        if (password is null)
            return false;

        return PasswordHasher.Matches(current.PasswordHash, password, current.Network!);
    }
}
