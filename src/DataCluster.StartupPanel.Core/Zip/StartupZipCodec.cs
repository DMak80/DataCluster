using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using DataCluster.StartupPanel.Core.Tls;
namespace DataCluster.StartupPanel.Core.Zip;

/// <summary>ZIP export/import настроек панели + сертов (arch/startup-panel/04-tls-zip.md §2):
/// settings.json (параметры формы) + отдельные файлы tls/ca.pem, tls/server.crt,
/// tls/server.key, tls/client.crt, tls/client.key. Import — fail-fast валидация:
/// битый ZIP/JSON — ошибка; при наличии tls/ — все 5 сертов парсятся и пакет
/// кладётся в память (режим Import), иначе — Generate.</summary>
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
                WriteEntry(zip, TlsPrefix + "server.crt", tls.ServerCertPem);
                WriteEntry(zip, TlsPrefix + "server.key", tls.ServerKeyPem);
                WriteEntry(zip, TlsPrefix + "client.crt", tls.ClientCertPem);
                WriteEntry(zip, TlsPrefix + "client.key", tls.ClientKeyPem);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Разобрать архив. Возвращает параметры и TLS-пакет (null — tls/ в
    /// архиве нет: режим остаётся Generate). Ошибки — ApplicationException
    /// (импорт не применяется, fail-fast).</summary>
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

            // Каталог tls/ ОБЯЗАТЕЛЕН (arch/startup-panel/04-tls-zip.md §2):
            // импорт без сертов — валидационная ошибка, молчаливая генерация
            // запрещена (старт в режиме Generate затёр бы серты другой установки).
            if (zip.GetEntry(TlsPrefix + "ca.pem") is null)
                throw new ApplicationException(
                    $"В архиве нет {TlsPrefix} — импорт без сертов не применяется");

            var tls = new TlsPackage(
                CaPem: ReadRequiredPem(zip, "tls/ca.pem"),
                ServerCertPem: ReadCertificate(zip, "tls/server.crt"),
                ServerKeyPem: ReadRequiredPem(zip, "tls/server.key"),
                ClientCertPem: ReadCertificate(zip, "tls/client.crt"),
                ClientKeyPem: ReadRequiredPem(zip, "tls/client.key"));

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

    private static string ReadRequiredPem(ZipArchive zip, string path)
        => ReadEntry(zip, path) ?? throw new ApplicationException($"В архиве нет {path}");

    private static string ReadCertificate(ZipArchive zip, string path)
    {
        var pem = ReadRequiredPem(zip, path);
        if (!pem.Contains("BEGIN CERTIFICATE", StringComparison.Ordinal))
            throw new ApplicationException($"{path} — не сертификат (PEM)");
        return pem;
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
