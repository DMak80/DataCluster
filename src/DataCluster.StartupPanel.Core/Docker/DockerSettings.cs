using System.Text.Json.Serialization;

using DataCluster.Shared.Docker;

namespace DataCluster.StartupPanel.Core.Docker;

/// <summary>Способ docker-подключения (arch/startup-panel/02-api.md §2.1).
/// Определяет применимые секции подключения: unix — локальный сокет;
/// tcp — Engine API (+mTLS); ssh — туннель через ssh://endpoint.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockerConnectionType
{
    /// <summary>Локальный сокет (дефолт; bind docker.sock).</summary>
    Unix,

    /// <summary>Engine API по tcp:// (+TLS при заданной секции).</summary>
    Tcp,

    /// <summary>SSH-туннель к демону (ssh://endpoint).</summary>
    Ssh,
}

/// <summary>Поля docker-подключения формы (arch/startup-panel/02-api.md §2.1):
/// способ подключения + endpoint Engine API + опциональные TLS (tcp) и SSH
/// (ssh) опции. Дефолт — локальный сокет `unix:///var/run/docker.sock`
/// (bind docker.sock). Секции хранят PEM-значения (панель не имеет файловой
/// системы с ключами хоста); перенос — ZIP settings.json
/// (arch/startup-panel/04-tls-zip.md §2).</summary>
public sealed class DockerSettings
{
    /// <summary>Способ подключения: unix | tcp | ssh (дефолт unix).</summary>
    public DockerConnectionType ConnectionType { get; set; } = DockerConnectionType.Unix;

    /// <summary>Endpoint Engine API: unix:// | tcp://[host][:port] | ssh://[user@]host[:port].</summary>
    public string Endpoint { get; set; } = StartupDefaults.PlainHostEndpoint;

    /// <summary>mTLS для tcp:// (все три PEM обязательны) — null: без TLS.</summary>
    public DockerConnectionTls? Tls { get; set; }

    /// <summary>SSH-транспорт для ssh:// (ключ обязателен, fingerprint опционален) — null: без SSH.</summary>
    public DockerConnectionSsh? Ssh { get; set; }

    /// <summary>Валидация подключения по способу (arch/startup-panel/02-api.md §2.1).
    /// Текст ошибки — для HTTP 400 / импорта ZIP; null — валидно.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
            return "Docker endpoint не задан";
        EndpointScheme scheme;
        try
        {
            scheme = EndpointScheme.Parse(Endpoint);
        }
        catch (ApplicationException e)
        {
            return $"Docker endpoint невалиден: {e.Message}";
        }

        var expected = ConnectionType switch
        {
            DockerConnectionType.Unix => EndpointScheme.Unix,
            DockerConnectionType.Tcp => EndpointScheme.Tcp,
            _ => EndpointScheme.Ssh,
        };
        if (!string.Equals(scheme.Scheme, expected, StringComparison.Ordinal))
            return $"Docker endpoint {Endpoint} не соответствует способу {ConnectionType.ToString().ToLowerInvariant()}";

        if (ConnectionType == DockerConnectionType.Unix)
        {
            if (Tls is not null || Ssh is not null)
                return "Секции tls/ssh неприменимы к способу unix (локальный сокет)";
            return null;
        }

        if (ConnectionType == DockerConnectionType.Tcp)
        {
            if (Ssh is not null)
                return "Секция ssh неприменима к способу tcp";
            if (Tls is { } tls && (string.IsNullOrWhiteSpace(tls.CaPem)
                || string.IsNullOrWhiteSpace(tls.ClientCertPem) || string.IsNullOrWhiteSpace(tls.ClientKeyPem)))
                return "TLS docker-подключения задан частично — нужны CA, клиентский серт и ключ (PEM)";
            return null;
        }

        // Ssh: tls неприменим, ключ обязателен.
        if (Tls is not null)
            return "Секция tls неприменима к способу ssh";
        if (Ssh is null || string.IsNullOrWhiteSpace(Ssh.KeyPem))
            return "SSH-транспорт задан без ключа (keyPem обязателен)";
        return null;
    }

    /// <summary>Маппинг TLS-секции в опции фабрики (null — TLS не задан).
    /// Отдельная чистая функция — юнит-тест маппинга без сети.</summary>
    public DockerTlsOptions? ToTlsOptions() => Tls is null
        ? null
        : new DockerTlsOptions
        {
            CaPem = Tls.CaPem,
            ClientCertPem = Tls.ClientCertPem,
            ClientKeyPem = Tls.ClientKeyPem,
        };

    /// <summary>Маппинг SSH-секции в опции фабрики (null — SSH не задан).</summary>
    public SshTunnelOptions? ToSshOptions() => Ssh is null
        ? null
        : new SshTunnelOptions
        {
            KeyPem = Ssh.KeyPem,
            FingerprintSha256 = string.IsNullOrWhiteSpace(Ssh.FingerprintSha256)
                ? null
                : Ssh.FingerprintSha256.Trim(),
        };

    /// <summary>Фабрика движков из параметров подключения. Частичный TLS-материал —
    /// fail-fast фабрики (DockerEngineFactory), валидация — вызывающий.</summary>
    public DockerEngineFactory CreateFactory()
        => new(ToTlsOptions(), ToSshOptions());
}

/// <summary>TLS-опции подключения к Engine API (tcp:// + mTLS).</summary>
public sealed class DockerConnectionTls
{
    /// <summary>PEM CA демона docker.</summary>
    public string? CaPem { get; set; }

    /// <summary>PEM клиентского серта.</summary>
    public string? ClientCertPem { get; set; }

    /// <summary>PEM приватного ключа клиента (PKCS#8).</summary>
    public string? ClientKeyPem { get; set; }
}

/// <summary>SSH-опции подключения к Engine API (туннель через ssh://endpoint).</summary>
public sealed class DockerConnectionSsh
{
    /// <summary>PEM приватного ключа (пароли вне канона).</summary>
    public string? KeyPem { get; set; }

    /// <summary>SHA-256 fingerprint хост-ключа (ssh-keygen-формат); null — TOFU.</summary>
    public string? FingerprintSha256 { get; set; }
}
