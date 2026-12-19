using System.Security.Cryptography;

namespace DataCluster.StartupPanel.Core;

/// <summary>Канонический хэш пароля панели (arch/etcdnode/00-etcd-contract.md §7):
/// SHA-256(UTF-8(password + network)), префикс `$sha256$`, hex — строчными.
/// Класс без состояния; пароль и хэш в логи не пишутся.</summary>
public static class PasswordHasher
{
    public static string Compute(string password, string network)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(password + network);
        return "$sha256$" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
