using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using DataCluster.StartupPanel.Core.Tls;
namespace DataCluster.StartupPanel.Core.Zip;

/// <summary>ZIP export/import настроек панели + TLS (arch/startup-panel/04-tls-zip.md §2):
/// settings.json + tls/ca.pem, ca.key, server.crt/key, client.crt/key. Import —
/// fail-fast: битые материалы и неполный набор не применяются; серт панели в
/// ZIP не входит.</summary>
public static class StartupZipCodec
{
    private const string SettingsEntry = "settings.json";
    private const string TlsPrefix = "tls/";

    // camelCase — канон settings.json (arch/startup-panel/04-tls-zip.md §2, как
    // JSON API); импорт регистронезависимый: архив в PascalCase (прежние
    // выгрузки) не должен молча превращаться в дефолты.
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Собрать архив: всегда settings.json; каталог tls/ — только при
    /// готовом пакете (export без TLS — архив только с настройками).</summary>
    public static byte[] Export(StartupParameters parameters, TlsPackage? tls)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var settings = zip.CreateEntry(SettingsEntry, CompressionLevel.Optimal);
            using (var writer = new StreamWriter(settings.Open(), Encoding.UTF8))
                writer.Write(JsonSerializer.Serialize(parameters, Json));

            if (tls is not null)
            {
                WriteEntry(zip, TlsPrefix + "ca.pem", tls.CaPem);
                WriteEntry(zip, TlsPrefix + "ca.key", tls.CaKeyPem
                    ?? throw new ApplicationException("TLS runtime package incomplete: CaKeyPem is missing"));
                WriteEntry(zip, TlsPrefix + "server.crt", tls.ServerCertPem);
                WriteEntry(zip, TlsPrefix + "server.key", tls.ServerKeyPem);
                WriteEntry(zip, TlsPrefix + "client.crt", tls.ClientCertPem);
                WriteEntry(zip, TlsPrefix + "client.key", tls.ClientKeyPem);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Разобрать архив. Возвращает параметры и TLS-пакет. Ошибки —
    /// ApplicationException (импорт не применяется, fail-fast).</summary>
    public static (StartupParameters Parameters, TlsPackage? Tls) Import(Stream zipStream)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (InvalidDataException e)
        {
            throw new ApplicationException("Архив настроек повреждён (не ZIP)", e);
        }

        using (zip)
        {
            var settingsEntry = zip.GetEntry(SettingsEntry)
                ?? throw new ApplicationException($"В архиве нет {SettingsEntry}");
            string settingsJson;
            using (var reader = new StreamReader(settingsEntry.Open(), Encoding.UTF8))
                settingsJson = reader.ReadToEnd();

            StartupParameters? parameters;
            try
            {
                parameters = JsonSerializer.Deserialize<StartupParameters>(settingsJson, Json);
            }
            catch (JsonException e)
            {
                throw new ApplicationException("settings.json в архиве невалиден", e);
            }

            if (parameters is null)
                throw new ApplicationException("settings.json в архиве пуст");
            if (parameters.Validate() is { } validationError)
                throw new ApplicationException($"Настройки в архиве невалидны: {validationError}");

            // Каталог tls/ ОБЯЗАТЕЛЕН: импорт без полного набора — ошибка.
            if (zip.GetEntry(TlsPrefix + "ca.pem") is null)
                throw new ApplicationException(
                    $"В архиве нет {TlsPrefix} — импорт без сертов не применяется");

            var tls = new TlsPackage(
                CaPem: ReadCertificate(zip, "tls/ca.pem"),
                CaKeyPem: ReadRsaPrivateKey(zip, "tls/ca.key"),
                ServerCertPem: ReadCertificate(zip, "tls/server.crt"),
                ServerKeyPem: ReadRsaPrivateKey(zip, "tls/server.key"),
                ClientCertPem: ReadCertificate(zip, "tls/client.crt"),
                ClientKeyPem: ReadRsaPrivateKey(zip, "tls/client.key"));

            // Режим нормализуется по факту tls/ в архиве: tlsMode из
            // settings.json игнорируется — серты не затираются генерацией.
            parameters.TlsMode = StartupTlsMode.Import;
            return (parameters, tls);
        }
    }

    private static void WriteEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }

    private static string ReadCertificate(ZipArchive zip, string path)
    {
        var pem = ReadEntry(zip, path)
            ?? throw new ApplicationException($"В архиве нет {path} — импорт не применяется");
        try
        {
            _ = X509CertificateLoader.LoadCertificate(GetPemBytes(pem, "CERTIFICATE", path));
        }
        catch (Exception e) when (e is ApplicationException == false)
        {
            throw new ApplicationException($"{path} — невалидный сертификат", e);
        }
        return pem;
    }

    private static string ReadRsaPrivateKey(ZipArchive zip, string path)
    {
        var pem = ReadEntry(zip, path)
            ?? throw new ApplicationException($"В архиве нет {path} — импорт не применяется");
        if (!pem.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal)
            && !pem.Contains("BEGIN RSA PRIVATE KEY", StringComparison.Ordinal))
            throw new ApplicationException($"{path} — не закрытый ключ (PEM)");

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(pem);
        }
        catch (Exception e)
        {
            throw new ApplicationException($"{path} — невалидный закрытый RSA-ключ", e);
        }
        return pem;
    }

    private static byte[] GetPemBytes(string pem, string label, string path)
    {
        var base64 = string.Concat(pem
            .Split('\n')
            .Where(line => !line.Contains("-----", StringComparison.Ordinal))
            .Select(line => line.Trim()));
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (Exception e)
        {
            throw new ApplicationException($"{path} — невалидный сертификат", e);
        }
    }

    private static string? ReadEntry(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null)
            return null;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
