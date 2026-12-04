using System.Collections.ObjectModel;
using System.Linq;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>界面用的一行“池占用”。</summary>
public sealed class PoolRowView
{
    public PoolRowView(PoolSnapshot snapshot)
    {
        Name = snapshot.Name;
        Capacity = snapshot.Capacity;
        Active = snapshot.Active;
        Usage = snapshot.Capacity > 0 ? (double)snapshot.Active / snapshot.Capacity : 0.0;
        UsageText = (Usage * 100.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    public string Name { get; }
    public int Capacity { get; }
    public int Active { get; }
    public double Usage { get; }
    public string UsageText { get; }
}

/// <summary>容器页：当前会话最后一帧 pool_log 的池占用。</summary>
public sealed class ContainerTabViewModel : ObservableObject
{
    private int _version;

    public ObservableCollection<PoolRowView> Pools { get; } = new();

    public int Version => _version;

    public void Update(PoolSample sample)
    {
        var rows = sample.Pools
            .Select(p => new PoolRowView(p))
            .OrderByDescending(p => p.Usage)
            .ToList();

        Pools.Clear();
        foreach (PoolRowView row in rows)
        {
            Pools.Add(row);
        }
        _version++;
        OnPropertyChanged(nameof(Version));
    }

    public void Clear()
    {
        Pools.Clear();
        _version++;
        OnPropertyChanged(nameof(Version));
    }
}
