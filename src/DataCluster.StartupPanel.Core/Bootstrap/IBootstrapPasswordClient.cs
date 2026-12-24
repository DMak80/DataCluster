namespace DataCluster.StartupPanel.Core.Bootstrap;

/// <summary>Итог бутстрап-вызова POST /api/etcd/password
/// (arch/startup-panel/03-startup-process.md §3): 200 — Accepted,
/// любой не-200 HTTP — Rejected, сеть/TLS/таймаут — Unreachable.</summary>
public enum BootstrapPasswordStatus
{
    Accepted,
    Rejected,
    Unreachable,
}

/// <summary>Результат бутстрап-вызова без пароля и тела ответа (секреты не
/// попадают в Error/ToString).</summary>
public sealed record BootstrapPasswordResult(
    BootstrapPasswordStatus Status, int? HttpStatus = null, string? Error = null)
{
    public static BootstrapPasswordResult Success() => new(BootstrapPasswordStatus.Accepted);
    public static BootstrapPasswordResult HttpRejected(int status) => new(BootstrapPasswordStatus.Rejected, status);
    public static BootstrapPasswordResult NetworkFailure(string error) =>
        new(BootstrapPasswordStatus.Unreachable, Error: error);
}

/// <summary>Бутстрап-клиент EtcdNode API (Core): единственный исходящий вызов
/// панели к API узла — передача пароля etcd seed-контейнеру.</summary>
public interface IBootstrapPasswordClient : IDisposable
{
    Task<BootstrapPasswordResult> PostPasswordAsync(Uri endpoint, string password, CancellationToken ct);
}
