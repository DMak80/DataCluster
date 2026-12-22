namespace DataCluster.EtcdNode.App.Loops;

/// <summary>Гейт «auth завершён» (задача 6, arch/etcdnode/processes/g-etcd-auth.md §1):
/// hosted-сервисы циклов и поллер настроек ожидают его перед первым тиком — циклы
/// не работают, пока <see cref="DataCluster.EtcdNode.Core.Provisioning.Processes.EtcdAuthProcess"/>
/// не подтвердил креды (и для seed — не завершил бутстрап); /healthz открыт и во
/// время бутстрапа. Открывается ОДИН раз (<see cref="Open"/>), после завершения
/// auth-процесса (и best-effort перезагрузки конфигурации managed/external).</summary>
public sealed class EtcdAuthGate
{
    private readonly TaskCompletionSource _completed =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Ожидание открытия гейта; отмена — штатная остановка хоста.</summary>
    public Task WaitAsync(CancellationToken ct) => _completed.Task.WaitAsync(ct);

    /// <summary>Открыть гейт (идемпотентно: повторный вызов — no-op).</summary>
    public void Open() => _completed.TrySetResult();
}
