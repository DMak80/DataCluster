using System.Security.Cryptography;
using System.Text;

namespace DataCluster.AdminPanel.Core;

/// <summary>
/// Канонический хэш пароля панели (arch/etcdnode/00-etcd-contract.md §7):
/// <c>$sha256$&lt;hex&gt;</c>, hex = SHA-256(UTF8(пароль + имя сети)).
/// </summary>
public static class PasswordHasher
{
    public const string Prefix = "$sha256$";

    public static string Compute(string password, string network)
        => Prefix + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(password + network))).ToLowerInvariant();

    /// <summary>Формат канонического хэша: префикс и 64 lowercase-hex символа.</summary>
    public static bool IsCanonical(string? hash)
    {
        if (hash is null || hash.Length != Prefix.Length + 64
            || !hash.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        foreach (var c in hash.AsSpan(Prefix.Length))
        {
            if (c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
                return false;
        }

        return true;
    }

    /// <summary>Constant-time-сравнение вычисленного и сохранённого хэша.</summary>
    public static bool Matches(string? hash, string password, string network)
    {
        if (!IsCanonical(hash))
            return false;
        var actual = Encoding.UTF8.GetBytes(Compute(password, network));
        var expected = Encoding.UTF8.GetBytes(hash!);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
