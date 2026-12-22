using System.Security.Cryptography.X509Certificates;
using DataCluster.Shared.Tls;
using Microsoft.AspNetCore.Http;

namespace DataCluster.EtcdNode.App.Api;

/// <summary>Опции <see cref="EtcdNodeApiAuthMiddleware"/>: Enabled=false —
/// pass-through (режим AllowInsecureHttp, только in-memory WAF-тесты);
/// Trust — слот доверия (CurrentCa текущей фазы). Инвариант: Enabled=true ⇒
/// Trust.CurrentCa ≠ null — guard в конструкторе (fail-fast при конфигурировании,
/// не пер-запросный 500 — прецедент ClientCertAuthOptions).</summary>
public sealed record EtcdNodeApiAuthOptions(bool Enabled, ApiTrustSlot Trust);

/// <summary>401/403-политика клиентского серта EtcdNode API-грани
/// (09-api-sections.md §2/§4/§6; замена Shared.Tls.ClientCertAuthMiddleware —
/// тот не знает про слот доверия и бутстрап-фазу). Валидный клиентский серт
/// ТОЛЬКО на префиксе /api: без серта или с сертом, не прошедшим цепочку к
/// CurrentCa слота — 401. В фазе бутстрапа (BootstrapActive) временный CA +
/// CN seed принимаются ТОЛЬКО для POST /api/etcd/password — остальное 403.
/// /healthz и /metrics — открытая грань доверенной docker-сети: присланный
/// серт игнорируется. Shared.Tls.ClientCertAuthMiddleware НЕ меняется (используется
/// иными воркерами).</summary>
public sealed class EtcdNodeApiAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly EtcdNodeApiAuthOptions _options;

    public EtcdNodeApiAuthMiddleware(RequestDelegate next, EtcdNodeApiAuthOptions options)
    {
        if (options.Enabled && options.Trust.CurrentCa is null)
            throw new InvalidOperationException(
                "EtcdNodeApiAuthOptions: Enabled=true requires Trust.CurrentCa");
        _next = next;
        _options = options;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // 1) WAF-режим (AllowInsecureHttp): без TLS-грани — pass-through.
        if (!_options.Enabled)
        {
            await _next(context);
            return;
        }

        // 2) Открытая грань: всё, кроме точного сегмент-префикса /api
        // ("/api" или "/api/…", case-insensitive; "/apifoo" — не /api).
        // (/healthz, /metrics — открытая зона доверенной docker-сети.)
        var path = context.Request.Path.Value ?? "/";
        if (!path.Equals("/api", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // 3) Нет клиентского серта — 401 (без тела, без WWW-Authenticate; 09 §6).
        var certificate = context.Connection.ClientCertificate;
        if (certificate is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // 4) Серт не проходит цепочку к CurrentCa слота — 401.
        if (!TlsChain.ValidateChain(certificate, _options.Trust.CurrentCa!))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // 5) Бутстрап-фаза (09 §4): временный CA + CN seed — ТОЛЬКО для
        // POST /api/etcd/password; любое иное в фазе бутстрапа — 403.
        if (_options.Trust.BootstrapActive)
        {
            var isBootstrapPasswordOp =
                path.Equals("/api/etcd/password", StringComparison.OrdinalIgnoreCase)
                && HttpMethods.IsPost(context.Request.Method);
            if (!isBootstrapPasswordOp
                || !string.Equals(
                    ClientCertificateSubject.CommonName(certificate),
                    "seed", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }

        // 6) Валидный серт текущей фазы — пропустить дальше.
        await _next(context);
    }
}

/// <summary>Извлечение CN из subject клиентского серта (09 §2: CN берётся
/// ТОЛЬКО из subject, сравнение ТОЧНОЕ — без подстановочных CN и сравнения по
/// префиксу имени или роли). Формат subject — X.500 distinguished name
/// ("CN=seed" либо "CN=seed,O=…"); CN узлов контура — простые токены.</summary>
internal static class ClientCertificateSubject
{
    public static string? CommonName(X509Certificate2 certificate)
    {
        foreach (var part in certificate.Subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(3).Trim();
        }

        return null;
    }
}
