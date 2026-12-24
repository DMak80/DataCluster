using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Services;

/// <summary>Имена env, инжектируемых лидером EtcdNode в контейнер сервиса
/// (arch/etcdnode/processes/e-services.md §3, §5): в декларацию не входят;
/// для adminpanel — канонические имена arch/adminpanel/01-architecture.md §8.</summary>
public static class ServiceClientEnv
{
    public const string AdminPanelName = "adminpanel";
    public const string AdminPanelPasswordHash = "ADMINPANEL_AUTH__PASSWORD_HASH";
    public const string AdminPanelTlsCert = "ADMINPANEL_TLS__CERT";
    public const string AdminPanelTlsKey = "ADMINPANEL_TLS__KEY";

    public static string Prefix(string serviceName)
        => serviceName.ToUpperInvariant().Replace('-', '_');

    public static string ClientCert(string serviceName)
        => $"{Prefix(serviceName)}_API__TLS__CLIENT_CERT";

    public static string ClientKey(string serviceName)
        => $"{Prefix(serviceName)}_API__TLS__CLIENT_KEY";

    public static string ClientCa(string serviceName)
        => $"{Prefix(serviceName)}_API__TLS__CLIENT_CA_PEM";
}

/// <summary>Чтение etcd-материала для инжекта в env сервиса
/// (e-services.md §3, §5): только лидер, через аутентифицированный gateway;
/// отсутствие/битый материал/отказ чтения — лог без значений, без исключения;
/// недоступная часть не инжектируется и повторится на следующем тике.</summary>
internal sealed class ServiceClientEnvReader(
    IEtcdGateway etcd,
    string[] endpoints,
    ILogger logger)
{
    public async Task<IReadOnlyDictionary<string, string>> ReadAsync(
        ServiceDeclaration declaration, CancellationToken ct)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        if (declaration.ApiClient)
            await ReadTlsAsync(declaration.Name, env, ct);
        if (string.Equals(declaration.Name, ServiceClientEnv.AdminPanelName, StringComparison.Ordinal))
            await ReadAdminPanelSettingsAsync(env, ct);
        return env;
    }

    private async Task ReadTlsAsync(
        string serviceName, Dictionary<string, string> env, CancellationToken ct)
    {
        var clientKey = $"/workers/api_tls/clients/{serviceName}";
        var client = await ReadKeyAsync(clientKey, serviceName, "client-cert-read", ct);
        if (client is null)
            return;
        var material = ApiTlsJson.ParseClient(client);
        if (material is null)
        {
            LogUnavailable(serviceName, "client-cert-read", "client certificate JSON is broken");
            return;
        }
        if (!IsValidPair(material.CertPem, material.KeyPem))
        {
            LogUnavailable(serviceName, "client-cert-read", "client certificate PEM is invalid");
            return;
        }

        var server = await ReadKeyAsync(
            EtcdDomainKeys.CertKey, serviceName, "client-ca-read", ct);
        if (server is null)
            return;
        var serverMaterial = ApiTlsJson.ParseServer(server);
        if (serverMaterial is null)
        {
            LogUnavailable(serviceName, "client-ca-read", "server API TLS JSON is broken");
            return;
        }
        var caPem = serverMaterial.ClientCaPem;
        if (string.IsNullOrWhiteSpace(caPem))
        {
            LogUnavailable(serviceName, "client-ca-read", "client_ca_pem is missing");
            return;
        }
        if (!IsValidCa(caPem))
        {
            LogUnavailable(serviceName, "client-ca-read", "client_ca_pem is invalid");
            return;
        }

        env[ServiceClientEnv.ClientCert(serviceName)] = material.CertPem;
        env[ServiceClientEnv.ClientKey(serviceName)] = material.KeyPem;
        env[ServiceClientEnv.ClientCa(serviceName)] = caPem;
    }

    private async Task ReadAdminPanelSettingsAsync(
        Dictionary<string, string> env, CancellationToken ct)
    {
        await ReadSettingAsync(
            SettingsKeys.AdminPanelPasswordHash,
            ServiceClientEnv.AdminPanelPasswordHash, env, ct);
        await ReadSettingAsync(
            SettingsKeys.AdminPanelTlsCert,
            ServiceClientEnv.AdminPanelTlsCert, env, ct);
        await ReadSettingAsync(
            SettingsKeys.AdminPanelTlsKey,
            ServiceClientEnv.AdminPanelTlsKey, env, ct);
    }

    private async Task ReadSettingAsync(
        string key, string envName, Dictionary<string, string> env, CancellationToken ct)
    {
        var value = await ReadKeyAsync(key, ServiceClientEnv.AdminPanelName, "adminpanel-settings-read", ct);
        if (!string.IsNullOrWhiteSpace(value))
            env[envName] = value;
    }

    private async Task<string?> ReadKeyAsync(
        string key, string serviceName, string operation, CancellationToken ct)
    {
        if (endpoints.Length == 0)
        {
            LogUnavailable(serviceName, operation, "etcd endpoints are not set");
            return null;
        }
        foreach (var endpoint in endpoints)
        {
            var read = await etcd.GetAsync(endpoint, key, ct);
            ct.ThrowIfCancellationRequested();
            if (!read.IsSuccess)
            {
                LogUnavailable(serviceName, operation,
                    read.Error?.Message ?? "etcd get failed");
                return null;
            }
            if (read.Value is null || string.IsNullOrWhiteSpace(read.Value.Value))
            {
                LogUnavailable(serviceName, operation, $"{key} is missing");
                return null;
            }
            return read.Value.Value;
        }
        LogUnavailable(serviceName, operation, "etcd endpoints are not set");
        return null;
    }

    private void LogUnavailable(string serviceName, string operation, string reason)
        => logger.LogWarning(
            "service={Name} operation={Operation} reason={Reason}",
            serviceName, operation, reason);

    private static bool IsValidPair(string certPem, string keyPem)
    {
        if (string.IsNullOrWhiteSpace(certPem) || string.IsNullOrWhiteSpace(keyPem))
            return false;
        try
        {
            using var _ = X509Certificate2.CreateFromPem(certPem, keyPem);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
        {
            return false;
        }
    }

    private static bool IsValidCa(string caPem)
    {
        try
        {
            using var _ = X509Certificate2.CreateFromPem(caPem);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException or FormatException)
        {
            return false;
        }
    }
}
