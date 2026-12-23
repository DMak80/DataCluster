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

/// <summary>401/403/404-политика секций и CN клиентского серта EtcdNode
/// API-грани (09-api-sections.md §1–§2, §4, §6–§7; замена
/// Shared.Tls.ClientCertAuthMiddleware — тот не знает про слот доверия,
/// секции и бутстрап-фазу). Валидный клиентский серт ТОЛЬКО на префиксе /api:
/// без серта или с сертом, не прошедшим цепочку к CurrentCa слота — 401
/// (до проверки секции); /healthz и /metrics — открытая грань доверенной
/// docker-сети (присланный серт игнорируется). Открытая зона discovery:
/// только GET точного пути /api/discovery/nodes (допустим завершающий '/') —
/// pass-through без серта. В фазе бутстрапа (BootstrapActive) временный CA +
/// CN seed принимаются ТОЛЬКО для POST /api/etcd/password — остальное 403.
/// Вне бутстрапа секция пути (первый сегмент после /api/: etcd, admin-panel,
/// s3worker) определяет требуемый CN (etcdnode, adminpanel, s3worker):
/// неизвестный раздел — 404 независимо от CN; CN ≠ требуемому
/// (OrdinalIgnoreCase, без префиксов и wildcard) — 403; иначе pass-through
/// к обработчику/маршрутизации (s3worker зарезервирован без операций → 404).
/// WAF-режим (Enabled=false, AllowInsecureHttp) — полный pass-through.
/// Shared.Tls.ClientCertAuthMiddleware НЕ меняется (используется иными
/// воркерами).</summary>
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
        if (!IsApiPath(path))
        {
            await _next(context);
            return;
        }

        // 3) Открытая зона discovery (09 §1/§7): только GET точного пути
        // /api/discovery/nodes (допустим завершающий '/') — pass-through без
        // серта; не-GET discovery идёт на шаг «нет ClientCertificate» → 401.
        if (HttpMethods.IsGet(context.Request.Method) && IsDiscoveryNodes(path))
        {
            await _next(context);
            return;
        }

        // 4) Нет клиентского серта — 401 (без тела; 09 §6).
        var certificate = context.Connection.ClientCertificate;
        if (certificate is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // 5) Серт не проходит цепочку к CurrentCa слота — 401.
        if (!TlsChain.ValidateChain(certificate, _options.Trust.CurrentCa!))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // 6) Бутстрап-фаза (09 §4): временный CA + CN seed — ТОЛЬКО для
        // POST /api/etcd/password; любое иное в фазе бутстрапа — 403.
        var commonName = ClientCertificateSubject.CommonName(certificate);
        if (_options.Trust.BootstrapActive)
        {
            var isBootstrapPasswordOp =
                path.Equals("/api/etcd/password", StringComparison.OrdinalIgnoreCase)
                && HttpMethods.IsPost(context.Request.Method)
                && string.Equals(commonName, "seed", StringComparison.OrdinalIgnoreCase);
            if (!isBootstrapPasswordOp)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await _next(context);
            return;
        }

        // 7) Секция пути (09 §2): первый сегмент после /api/ — etcd,
        // admin-panel или s3worker; иначе/нет сегмента → неизвестный раздел → 404.
        var section = SectionOf(path);
        if (section is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // 8) CN секции (09 §2/§7): точное сравнение без wildcard/префиксов;
        // чужой CN на известной секции — 403 (в т.ч. на /api/s3worker/*).
        var requiredCn = section.Value switch
        {
            ApiSection.Etcd => "etcdnode",
            ApiSection.AdminPanel => "adminpanel",
            ApiSection.S3Worker => "s3worker",
            _ => null,
        };
        if (requiredCn is null
            || !string.Equals(commonName, requiredCn, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // 9) Секция и CN совпали — к обработчику/маршрутизации (s3worker без
        // операций → 404, §7).
        await _next(context);
    }

    private static bool IsApiPath(string path)
        => path.Equals("/api", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);

    private static bool IsDiscoveryNodes(string path)
        => path.Equals("/api/discovery/nodes", StringComparison.OrdinalIgnoreCase)
           || path.Equals("/api/discovery/nodes/", StringComparison.OrdinalIgnoreCase);

    // Первый сегмент после /api/: "etcd" → Etcd, "admin-panel" → AdminPanel,
    // "s3worker" → S3Worker; иначе/нет сегмента → null (неизвестный раздел).
    private static ApiSection? SectionOf(string path)
    {
        const string prefix = "/api/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;
        var rest = path.Substring(prefix.Length);
        var slash = rest.IndexOf('/');
        var segment = slash < 0 ? rest : rest.Substring(0, slash);
        if (segment.Equals("etcd", StringComparison.OrdinalIgnoreCase))
            return ApiSection.Etcd;
        if (segment.Equals("admin-panel", StringComparison.OrdinalIgnoreCase))
            return ApiSection.AdminPanel;
        if (segment.Equals("s3worker", StringComparison.OrdinalIgnoreCase))
            return ApiSection.S3Worker;
        return null;
    }

    private enum ApiSection
    {
        Etcd,
        AdminPanel,
        S3Worker,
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
