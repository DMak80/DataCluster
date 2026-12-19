using System.Collections;
using Microsoft.Extensions.Configuration;

namespace DataCluster.AdminPanel.Api.Configuration;

/// <summary>
/// Env-источник панели: ADMINPANEL_ETCD__ENDPOINTS__0 →
/// AdminPanel:Etcd:Endpoints:0 и ADMINPANEL_&lt;NAME__...&gt; →
/// AdminPanel:&lt;Name&gt;:... Наивный AddEnvironmentVariables("ADMINPANEL_")
/// терял бы корень AdminPanel:.
/// </summary>
public static class AdminPanelEnvironmentSource
{
    public const string Prefix = "ADMINPANEL_";

    public static IConfigurationBuilder AddAdminPanelEnvironment(
        this IConfigurationBuilder builder,
        Func<string, string?>? getenv = null)
    {
        getenv ??= Environment.GetEnvironmentVariable;
        return builder.Add(new AdminPanelEnvironmentSourceImpl(getenv));
    }

    private sealed class AdminPanelEnvironmentSourceImpl(Func<string, string?> getenv)
        : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder)
            => new Provider(getenv);
    }

    private sealed class Provider(Func<string, string?> getenv) : ConfigurationProvider
    {
        public override void Load()
        {
            Data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is not string key
                    || !key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                var value = getenv(key) ?? entry.Value?.ToString();
                if (value is null)
                    continue;
                Data[MapKey(key[Prefix.Length..])] = value;
            }
        }

        internal static string MapKey(string rest)
        {
            var segments = rest.Split("__", StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => segment.ToLowerInvariant());
            return "AdminPanel:" + string.Join(':', segments);
        }
    }
}
