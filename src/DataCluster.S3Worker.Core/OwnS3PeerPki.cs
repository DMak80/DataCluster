using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataCluster.S3Worker.Core;

// Клиентская копия peer-PKI ownS3 (../OwnS3/arch/owns3/07 §2,
// OwnS3.Protocol/PeerAuth) без кросс-репо ProjectReference.
// ECDSA P-256, подпись P1363 base64 по CanonicalForm(); expiresAtUnixMs ≤ 0 — бессрочный.
public static class OwnS3PeerPki
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public sealed record PeerCertificate(
        string Name, string PublicKeyPem, long IssuedAtUnixMs, long ExpiresAtUnixMs,
        string CaName, string Signature)
    {
        public string ToJson() => JsonSerializer.Serialize(this, Json);

        // Бросает при нечитаемом JSON или пустых обязательных полях (fail-fast загрузки).
        public static PeerCertificate FromJson(string json)
        {
            var cert = JsonSerializer.Deserialize<PeerCertificate>(json, Json)
                ?? throw new InvalidOperationException("peer certificate JSON is null");
            if (string.IsNullOrWhiteSpace(cert.Name) || string.IsNullOrWhiteSpace(cert.PublicKeyPem)
                || string.IsNullOrWhiteSpace(cert.CaName) || string.IsNullOrWhiteSpace(cert.Signature))
                throw new InvalidOperationException("peer certificate required fields are empty");
            return cert;
        }

        // Каноническая строка подписи CA (../OwnS3/arch/owns3/07 §2).
        public string CanonicalForm() =>
            $"{Name}\n{PublicKeyPem}\n{IssuedAtUnixMs}\n{ExpiresAtUnixMs}\n{CaName}";

        // Истёк ⟺ expiresAt положителен и наступил (≤ 0 — бессрочный).
        public bool IsExpired(DateTimeOffset now) =>
            ExpiresAtUnixMs > 0 && now.ToUnixTimeMilliseconds() >= ExpiresAtUnixMs;
    }

    public sealed record PeerTrustAnchor(string Name, string PublicKeyPem)
    {
        public string ToJson() => JsonSerializer.Serialize(this, Json);

        // Бросает при нечитаемом JSON или пустых обязательных полях.
        public static PeerTrustAnchor FromJson(string json)
        {
            var trust = JsonSerializer.Deserialize<PeerTrustAnchor>(json, Json)
                ?? throw new InvalidOperationException("peer trust anchor JSON is null");
            if (string.IsNullOrWhiteSpace(trust.Name) || string.IsNullOrWhiteSpace(trust.PublicKeyPem))
                throw new InvalidOperationException("peer trust anchor required fields are empty");
            return trust;
        }
    }

    // Новая пара CA: trust-anchor JSON {"name","publicKeyPem"} + приватный ключ PKCS#8 PEM.
    public static (string CaJson, string CaPrivatePem) CreateCa(string name)
    {
        using var ca = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var trust = new PeerTrustAnchor(name, NormalizePem(ca.ExportSubjectPublicKeyInfoPem()));
        return (trust.ToJson(), NormalizePem(ca.ExportPkcs8PrivateKeyPem()));
    }

    // Выпуск сертификата сервера: подпись CA — P1363 base64 по CanonicalForm();
    // expiresDays ≤ 0 — бессрочный (expiresAtUnixMs = 0).
    public static (PeerCertificate Cert, string PrivatePem) IssueServer(
        string name, PeerTrustAnchor ca, string caPrivatePem, DateTimeOffset at, int expiresDays = 0)
    {
        ArgumentNullException.ThrowIfNull(ca);
        using var caKey = ECDsa.Create();
        caKey.ImportFromPem(caPrivatePem);
        using var server = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKeyPem = NormalizePem(server.ExportSubjectPublicKeyInfoPem());
        var issued = at.ToUnixTimeMilliseconds();
        var expires = expiresDays <= 0 ? 0 : at.AddDays(expiresDays).ToUnixTimeMilliseconds();
        var canonical = $"{name}\n{publicKeyPem}\n{issued}\n{expires}\n{ca.Name}";
        var signature = Convert.ToBase64String(
            caKey.SignData(Encoding.UTF8.GetBytes(canonical), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        return (new PeerCertificate(name, publicKeyPem, issued, expires, ca.Name, signature),
            NormalizePem(server.ExportPkcs8PrivateKeyPem()));
    }

    // Сертификат валиден ⟺ caName совпадает ∧ подпись CA верна ∧ не истёк.
    // Тотальна на атакуемом входе: битый PEM / не-base64 подпись дают false, не исключение.
    public static bool Verify(PeerCertificate cert, PeerTrustAnchor trust, DateTimeOffset now)
    {
        if (cert is null || trust is null)
            return false;
        if (!string.Equals(cert.CaName, trust.Name, StringComparison.Ordinal))
            return false;
        if (cert.IsExpired(now))
            return false;
        try
        {
            using var caKey = ECDsa.Create();
            caKey.ImportFromPem(trust.PublicKeyPem);
            return caKey.VerifyData(Encoding.UTF8.GetBytes(cert.CanonicalForm()),
                Convert.FromBase64String(cert.Signature), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Тотальная проверка соответствия публичного и приватного ключа ECDSA по PEM.
    internal static bool KeyPairsMatch(string? publicPem, string? privatePem)
    {
        if (string.IsNullOrWhiteSpace(publicPem) || string.IsNullOrWhiteSpace(privatePem))
            return false;
        try
        {
            using var pub = ECDsa.Create();
            using var priv = ECDsa.Create();
            pub.ImportFromPem(publicPem);
            priv.ImportFromPem(privatePem);
            return pub.ExportSubjectPublicKeyInfo().AsSpan()
                .SequenceEqual(priv.ExportSubjectPublicKeyInfo());
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static string NormalizePem(string? pem)
        => pem is null ? string.Empty : pem.Replace("\r\n", "\n", StringComparison.Ordinal);
}
