using System.Collections.Concurrent;

namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>Решение лимитера: разрешено ли и сколько секунд ждать до конца окна.</summary>
public sealed record LoginRateDecision(bool Allowed, int RetryAfterSeconds);

/// <summary>Fixed-window лимитер попыток логина: 5 за 60 c на ключ клиента.</summary>
public interface ILoginRateLimiter
{
    LoginRateDecision TryAcquire(string clientKey);
}

/// <summary>Fixed-window 5/60 c: лимит проверяется ДО проверки пароля.</summary>
public sealed class LoginRateLimiter(TimeProvider timeProvider) : ILoginRateLimiter
{
    public const int MaxAttempts = 5;

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, (long WindowId, int Count)> _windows = new();

    public LoginRateDecision TryAcquire(string clientKey)
    {
        var now = timeProvider.GetUtcNow().UtcTicks;
        var windowId = now / Window.Ticks;
        var count = _windows.AddOrUpdate(
            clientKey,
            _ => (windowId, 1),
            (_, current) => current.WindowId == windowId ? (windowId, current.Count + 1) : (windowId, 1))
           .Count;
        EvictStaleWindows(windowId);
        return count <= MaxAttempts
            ? new LoginRateDecision(true, 0)
            : new LoginRateDecision(false, RetryAfterSeconds(now, windowId));
    }

    private void EvictStaleWindows(long currentWindowId)
    {
        foreach (var (key, window) in _windows)
            if (window.WindowId < currentWindowId)
                _windows.TryRemove(KeyValuePair.Create(key, window));
    }

    private static int RetryAfterSeconds(long nowTicks, long windowId)
    {
        var windowEndTicks = (windowId + 1) * Window.Ticks;
        var left = (int)Math.Ceiling(TimeSpan.FromTicks(windowEndTicks - nowTicks).TotalSeconds);
        return Math.Max(left, 1);
    }
}
