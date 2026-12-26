using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Http;

namespace DataCluster.S3Worker.App;

// Авторизация закрытой секции /api/* S3Worker по CN adminpanel
// (arch/s3worker/07-api.md §2). ClientCertAuthMiddleware (401 по цепочке к
// ca_pem) ставится перед ним; открытые /healthz и /metrics не проверяются.
public sealed class AdminPanelCnMiddleware
{
    private const string ExpectedCn = "adminpanel";
    private readonly RequestDelegate _next;

    public AdminPanelCnMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "/";
        if (!path.Equals("/api", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var certificate = context.Connection.ClientCertificate;
        if (certificate is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!string.Equals(CommonName(certificate), ExpectedCn, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await _next(context);
    }

    private static string? CommonName(X509Certificate2 certificate)
    {
        foreach (var part in certificate.Subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return trimmed[3..].Trim();
        }

        return null;
    }
}
