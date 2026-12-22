using System.Security.Cryptography.X509Certificates;

namespace DataCluster.EtcdNode.App.Api;

/// <summary>Слот доверия API-грани: CA, по которому прямо сейчас проверяются
/// клиентские сертификаты (09-api-sections.md §2/§4). Только в памяти процесса.
/// Инициализация (09 §4 «срок»): seed с BootstrapCaPem — временный CA
/// (BootstrapActive=true; клиентские сертификаты панели CN seed проверяются по
/// нему); иначе — CA контура (client_ca_pem ключа /workers/api_tls/etcdnode или
/// env-фоллбек). Переключение на CA контура (<see cref="SwapToContourCa"/>):
/// после бутстрапа (g §2 BOOTSTRAP_WRITE, OnTrustSwitch) либо при обнаружении
/// уже включённого auth у seed (`AUTH_PROBE` → `ETCD_AUTH_ENABLED`, g §2) —
/// временный CA больше не принимается, остаётся только CA контура. Чтение
/// CurrentCa/BootstrapActive — из middleware и обработчика password; запись —
/// только инициализация и переключение доверия.</summary>
public sealed class ApiTrustSlot
{
    private readonly object _sync = new();
    private X509Certificate2? _currentCa;
    private bool _bootstrapActive;

    public ApiTrustSlot(X509Certificate2? currentCa, bool bootstrapActive)
    {
        _currentCa = currentCa;
        _bootstrapActive = bootstrapActive;
    }

    /// <summary>CA проверки клиентских сертификатов ТЕКУЩЕЙ фазы.</summary>
    public X509Certificate2? CurrentCa
    {
        get { lock (_sync) return _currentCa; }
    }

    /// <summary>Фаза бутстрапа активна: временный CA + CN seed принимаются
    /// ТОЛЬКО для POST /api/etcd/password (09 §4).</summary>
    public bool BootstrapActive
    {
        get { lock (_sync) return _bootstrapActive; }
    }

    /// <summary>Переключение доверия после бутстрапа: временный CA → CA контура
    /// (09 §4 «после бутстрапа временный CA больше не принимается»).</summary>
    public void SwapToContourCa(X509Certificate2 contourCa)
    {
        lock (_sync)
        {
            _currentCa = contourCa;
            _bootstrapActive = false;
        }
    }

    /// <summary>Фаза бутстрапа: временный CA (клиентские сертификаты панели CN
    /// seed проверяются по нему до включения auth).</summary>
    public void UseBootstrapCa(X509Certificate2 bootstrapCa)
    {
        lock (_sync)
        {
            _currentCa = bootstrapCa;
            _bootstrapActive = true;
        }
    }
}
