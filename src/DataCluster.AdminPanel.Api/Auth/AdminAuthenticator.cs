using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>Проверка пароля единственного админа; хэш — из env (`AuthOptions.PasswordHash`), сеть — из API EtcdNode (`PanelSettingsStore`).</summary>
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
    IOptions<AuthOptions> auth,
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

        var hash = auth.Value.PasswordHash;
        if (!current.NetworkValid || !PasswordHasher.IsCanonical(hash))
        {
            logger.LogWarning("AdminPanel auth hash or network is missing/invalid — login is rejected (fail-closed)");
            return false;
        }

        if (password is null)
            return false;

        return PasswordHasher.Matches(hash, password, current.Network!);
    }
}
