using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.Etcd.Settings;

/// <summary>Текущие runtime-настройки панели; замена атомарная, отказ тика не затирает.</summary>
public sealed class PanelSettingsStore
{
    private volatile PanelSettingsSnapshot? _current;

    public PanelSettingsSnapshot? Current => _current;

    public void Replace(PanelSettingsSnapshot snapshot) => _current = snapshot;
}
