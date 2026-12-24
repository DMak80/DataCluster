using DataCluster.Shared.Core.DI;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>[Config]-POCO секции AdminPanel:Auth: срок cookie и Secure-политика.</summary>
[Config("AdminPanel:Auth")]
public sealed class AuthOptions
{
    /// <summary>Срок cookie-сессии; &lt;= 0 — fallback 8 ч.</summary>
    public double SessionHours { get; set; } = 8;

    /// <summary>Production — Always; тестовая фабрика задаёт Never (TestServer без TLS).</summary>
    public CookieSecurePolicy CookieSecurePolicy { get; set; } = CookieSecurePolicy.Always;

    /// <summary>Хэш пароля из env ADMINPANEL_AUTH__PASSWORD_HASH (ключ password_hash).</summary>
    [ConfigurationKeyName("password_hash")]
    public string? PasswordHash { get; set; }
}
