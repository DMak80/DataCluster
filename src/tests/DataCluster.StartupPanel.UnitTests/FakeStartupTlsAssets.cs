// Статические TLS-ассеты для юнит-тестов оркестратора (TESTS.md §1.4):
// реальные сертификаты генерируются один раз на сборку тестов, а прогоны
// получают готовый комплект вместо повторной генерации RSA 4096/2048 на каждом
// тесте. Это устраняет конкуренцию генерации ключей с 10-с бюджетом
// WaitFinishedAsync при сохранении проверок структуры и свежести bootstrap.
public static class FakeStartupTlsAssets
{
    private static readonly Lazy<(TlsPackage Tls, BootstrapTlsPackage Bootstrap)> Shared = new(CreateAsset);
    private static readonly Lazy<(TlsPackage Tls, BootstrapTlsPackage Bootstrap)> Alternate = new(CreateAsset);

    public static (TlsPackage Tls, BootstrapTlsPackage Bootstrap) Next(string host, string network)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(network);
        return Shared.Value;
    }

    /// <summary>Импортированный install-пакет (как после StartupZipCodec.Import):
    /// сертификаты панели и внутреннего клиента ещё не выпущены, CA-ключ валиден.</summary>
    public static TlsPackage ImportedTls()
    {
        var tls = Shared.Value.Tls;
        return tls with
        {
            PanelCertPem = null,
            PanelKeyPem = null,
            InternalClientCertPem = null,
            InternalClientKeyPem = null,
        };
    }

    /// <summary>Два заведомо разных комплекта подряд для проверки свежести каждого старта.</summary>
    public static Func<string, string, (TlsPackage Tls, BootstrapTlsPackage Bootstrap)> DistinctPair()
    {
        var first = Shared.Value;
        var second = Alternate.Value;
        var call = 0;
        return (_, _) => Interlocked.Increment(ref call) == 1 ? first : second;
    }

    private static (TlsPackage Tls, BootstrapTlsPackage Bootstrap) CreateAsset()
    {
        var tls = TlsGenerator.Generate();
        tls = TlsGenerator.WithPanelCertificate(tls, "docker-host", "dc-net");
        tls = TlsGenerator.WithInternalClient(tls);
        return (tls, TlsGenerator.GenerateBootstrap());
    }
}
