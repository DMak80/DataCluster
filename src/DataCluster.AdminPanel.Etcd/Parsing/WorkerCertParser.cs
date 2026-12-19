using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.AdminPanel.Etcd.Parsing;

/// <summary>Метаданные серта и (для серверного ключа) client_ca_pem.</summary>
public sealed record WorkerCertParseResult(
    WorkerApiCert? Cert,
    string? ClientCaPem,
    KeyParseError? Error,
    byte[]? RawData);

/// <summary>
/// Kv ключа /workers/api_tls/&lt;name&gt; → публичные метаданные серта.
/// Собственный key_pem здесь не читается; client_ca_pem выделяется только
/// для серверного ключа /workers/api_tls/etcdnode.
/// </summary>
public static class WorkerCertParser
{
    public static WorkerCertParseResult Parse(string key, Kv? kv, bool extractClientCa = false)
    {
        if (kv is null)
            return new(null, null, null, null);
        try
        {
            using var doc = JsonDocument.Parse(kv.Value);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("cert_pem", out var certPem)
                || certPem.ValueKind != JsonValueKind.String)
                return new(null, null, new(key, "missing cert_pem field"), null);

            using var cert = X509Certificate2.CreateFromPem(certPem.GetString()!);
            var san = new List<string>();
            foreach (var ext in cert.Extensions.OfType<X509SubjectAlternativeNameExtension>())
            {
                san.AddRange(ext.EnumerateDnsNames());
                san.AddRange(ext.EnumerateIPAddresses().Select(ip => ip.ToString()));
            }

            var clientCa = extractClientCa
                && root.TryGetProperty("client_ca_pem", out var ca)
                && ca.ValueKind == JsonValueKind.String
                ? ca.GetString()
                : null;

            return new(new WorkerApiCert(
                Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant(),
                cert.Subject,
                cert.Issuer,
                san,
                new DateTimeOffset(cert.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero),
                root.TryGetProperty("updated_unix", out var unix) && unix.ValueKind == JsonValueKind.Number
                    ? unix.GetInt64()
                    : 0,
                root.TryGetProperty("updated_by", out var by) && by.ValueKind == JsonValueKind.String
                    ? by.GetString()
                    : null), clientCa, null, cert.RawData);
        }
        catch (JsonException e)
        {
            return new(null, null, new(key, $"broken JSON: {e.Message}"), null);
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
        {
            return new(null, null, new(key, $"broken certificate PEM: {e.Message}"), null);
        }
    }
}
