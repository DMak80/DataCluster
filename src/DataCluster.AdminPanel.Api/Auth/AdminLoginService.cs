namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>Статус попытки логина.</summary>
public enum LoginStatus
{
    Ok,
    InvalidCredentials,
    RateLimited,
}

/// <summary>Результат попытки логина: статус + секунды до конца окна (для Retry-After).</summary>
public sealed record LoginResult(LoginStatus Status, int RetryAfterSeconds = 0);

/// <summary>Оркестратор логина: rate-limit до проверки пароля.</summary>
public interface IAdminLoginService
{
    LoginResult Login(string? password, string clientKey);
}

public sealed class AdminLoginService(ILoginRateLimiter rateLimiter, IAdminAuthenticator authenticator)
    : IAdminLoginService
{
    public LoginResult Login(string? password, string clientKey)
    {
        var decision = rateLimiter.TryAcquire(clientKey);
        if (!decision.Allowed)
            return new LoginResult(LoginStatus.RateLimited, decision.RetryAfterSeconds);

        return authenticator.Authenticate(password)
            ? new LoginResult(LoginStatus.Ok)
            : new LoginResult(LoginStatus.InvalidCredentials);
    }
}
