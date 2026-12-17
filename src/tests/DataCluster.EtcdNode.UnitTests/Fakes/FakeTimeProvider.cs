namespace DataCluster.EtcdNode.UnitTests.Fakes;

// Собственный управляемый TimeProvider (пакет
// Microsoft.Extensions.TimeProvider.Testing НЕ подключаем — прецедент
// src/tests/DataCluster.Shared.Metrics.UnitTests/WorkerMetricsInstrumentationTests.cs:11-16):
// время двигается только вызовом Advance, поэтому окна breaker'а и бюджеты
// пула проверяются детерминированно, без реальных задержек.
internal sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
{
    // Текущее «время процесса»: все окна/бюджеты считаются от него.
    public DateTimeOffset Now { get; private set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    // Продвинуть время вперёд (окно истекло/бюджет израсходован).
    public void Advance(TimeSpan delta) => Now += delta;
}
