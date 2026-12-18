namespace DataCluster.EtcdNode.App;

/// <summary>Текущий снапшот конфигурации агента (arch/etcdnode/01-agent.md §3):
/// циклы и надзор читают актуальные пороги/циклы/слепки отсюда (вместо
/// замороженных значений конструктора); обновление — атомарной заменой
/// ссылки (SettingsApplier / поллер настроек).</summary>
public sealed class EtcdNodeOptionsProvider(EtcdNodeOptions initial)
{
    private volatile EtcdNodeOptions _current = initial;

    public EtcdNodeOptions Current => _current;

    /// <summary>Атомарная замена снапшота (набор уже провалидирован
    /// апплайнером: невалидный сюда не доходит).</summary>
    public void Set(EtcdNodeOptions options) => _current = options;
}
