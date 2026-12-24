using DataCluster.StartupPanel.Core.Tls;
namespace DataCluster.StartupPanel.Core;

/// <summary>Потокобезопасное хранилище параметров формы и текущего TLS-пакета
/// В ПАМЯТИ (arch/startup-panel/01-module.md §2): без персистентности и
/// автосохранения — перезапуск панели сбрасывает к дефолтам; перенос —
/// ZIP export/import (StartupZipCodec).</summary>
public sealed class StartupParametersStore
{
    private readonly object _gate = new();
    private StartupParameters _current = new();
    private TlsPackage? _tls;
    private BootstrapTlsPackage? _bootstrap;

    /// <summary>Текущая копия параметров.</summary>
    public StartupParameters Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>Текущий TLS-пакет (null — ещё не сгенерирован и не импортирован).</summary>
    public TlsPackage? Tls
    {
        get
        {
            lock (_gate)
            {
                return _tls;
            }
        }
    }

    /// <summary>Заменить параметры (валидация — вызывающий, arch/startup-panel/02-api.md §2).</summary>
    public void Update(StartupParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        lock (_gate)
        {
            _current = parameters;
        }
    }

    /// <summary>Положить/заменить TLS-пакет (генерация или ZIP-импорт).</summary>
    public void SetTls(TlsPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        lock (_gate)
        {
            _tls = package;
        }
    }

    /// <summary>Временный бутстрап-материал текущего прогона: только память
    /// панели, в ZIP не входит (arch/startup-panel/04-tls-zip.md §1).</summary>
    public BootstrapTlsPackage? Bootstrap
    {
        get
        {
            lock (_gate)
            {
                return _bootstrap;
            }
        }
    }

    /// <summary>Положить/заменить бутстрап-материал прогона (генерация tls-settings).</summary>
    public void SetBootstrap(BootstrapTlsPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        lock (_gate)
        {
            _bootstrap = package;
        }
    }

    /// <summary>Очистить бутстрап-материал (начало нового прогона).</summary>
    public void ClearBootstrap()
    {
        lock (_gate)
        {
            _bootstrap = null;
        }
    }
}
