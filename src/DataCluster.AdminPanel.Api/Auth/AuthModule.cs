using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>Тело POST /api/auth/login: только пароль, имя пользователя не запрашивается.</summary>
public sealed record LoginRequest(string? Password);

/// <summary>Cookie-схема, default-deny guard и auth-эндпоинты панели.</summary>
public static class AuthModule
{
    public const string CookieName = "datacluster_adminpanel_session";
    public const string ApiPrefix = "/api";
    public const string LoginPath = "/api/auth/login";
    public const string HealthzPath = "/api/healthz";

    public static IServiceCollection AddCookieAuth(this IServiceCollection services)
    {
        services
           .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
           .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, o =>
            {
                o.Cookie.Name = CookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.SlidingExpiration = false;
                o.Events.OnRedirectToLogin = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                o.Events.OnRedirectToAccessDenied = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });

        services
           .AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
           .Configure<IOptions<AuthOptions>, ILogger<Program>>((o, auth, logger) =>
            {
                if (auth.Value.SessionHours <= 0)
                {
                    logger.LogWarning("AdminPanel:Auth:SessionHours <= 0 — falling back to 8 hours");
                    o.ExpireTimeSpan = TimeSpan.FromHours(8);
                }
                else
                {
                    o.ExpireTimeSpan = TimeSpan.FromHours(auth.Value.SessionHours);
                }

                o.Cookie.SecurePolicy = auth.Value.CookieSecurePolicy;
            });

        return services;
    }

    public static IApplicationBuilder UseApiAuthorization(this IApplicationBuilder app)
        => app.Use(ApiGuard);

    private static async Task ApiGuard(HttpContext context, Func<Task> next)
    {
        var path = context.Request.Path;
        var isApi = path.StartsWithSegments(ApiPrefix);
        var isException = PathEquals(path, LoginPath) || PathEquals(path, HealthzPath);
        if (isApi && !isException && context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                title = "Unauthorized",
                status = 401,
            }));
            return;
        }

        await next();
    }

    private static bool PathEquals(PathString path, string value)
        => path.Equals((PathString)value, StringComparison.OrdinalIgnoreCase);

    public static IEndpointRouteBuilder MapAuthApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
            LoginPath,
            async (LoginRequest request, IAdminLoginService service, HttpContext context) =>
            {
                var clientKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                var result = service.Login(request.Password, clientKey);
                if (result.Status == LoginStatus.Ok)
                {
                    var principal = MakePrincipal();
                    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
                    return Results.NoContent();
                }

                if (result.Status == LoginStatus.RateLimited)
                {
                    context.Response.Headers["Retry-After"] = result.RetryAfterSeconds.ToString();
                    return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests);
                }

                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, detail: "Invalid password");
            });

        endpoints.MapPost(
            "/api/auth/logout",
            async (HttpContext context) =>
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.NoContent();
            });

        endpoints.MapGet("/api/auth/me", (ClaimsPrincipal user) =>
            user.Identity?.IsAuthenticated == true
                ? Results.Ok(new MeDto(true))
                : Results.Problem(statusCode: StatusCodes.Status401Unauthorized));

        return endpoints;
    }

    private static ClaimsPrincipal MakePrincipal()
        => new(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "admin")],
            CookieAuthenticationDefaults.AuthenticationScheme));
}
