using DataCluster.StartupPanel.Core.Bootstrap;

// Фейк бутстрап-клиента Core: запоминает вызовы; Handler задаёт ответ
// и доводку seed. Без Handler возвращает 200 БЕЗ CompleteSeedBootstrap —
// happy path helper BuildWithApi задаёт Handler с CompleteSeedBootstrap.
public sealed class FakeBootstrapPasswordClient : IBootstrapPasswordClient
{
    public Func<Uri, string, Task<BootstrapPasswordResult>>? Handler { get; set; }
    public List<(Uri Endpoint, string Password)> Calls { get; } = [];

    public Task<BootstrapPasswordResult> PostPasswordAsync(
        Uri endpoint, string password, CancellationToken ct)
    {
        Calls.Add((endpoint, password));
        return Handler is null
            ? Task.FromResult(BootstrapPasswordResult.Success())
            : Handler(endpoint, password);
    }

    public void Dispose() { }
}
