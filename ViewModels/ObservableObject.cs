using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>最小 INotifyPropertyChanged 基类；只服务控制台 VM。</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>空名字 = 所有属性都可能变了；给“轮询后统一刷新”用。</summary>
    protected void NotifyAll() => OnPropertyChanged(string.Empty);

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}
