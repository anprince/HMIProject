using Hmi.Controls;

namespace Hmi.Studio.Services;

/// <summary>可停靠面板注册表实现（线程安全追加，顺序即插入/菜单顺序）</summary>
public sealed class PanelRegistry : IPanelRegistry
{
    private readonly List<IDockablePanelPlugin> _plugins = new();
    private readonly object _lock = new();

    public void Register(IDockablePanelPlugin plugin)
    {
        if (plugin == null) throw new ArgumentNullException(nameof(plugin));
        lock (_lock)
        {
            _plugins.Add(plugin);
        }
    }

    public IReadOnlyList<IDockablePanelPlugin> GetAll()
    {
        lock (_lock)
        {
            return _plugins.ToArray();
        }
    }
}
