using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using FoxholePreview.Interop;

namespace FoxholePreview.Model;

public sealed class SandboxStatus : INotifyPropertyChanged
{
    private int _processCount;
    private string _lastAction = string.Empty;
    private bool _busy;

    public SandboxStatus(string name, string? borderColor, bool enabled)
    {
        Name = name;
        BorderColor = borderColor;
        Enabled = enabled;
    }

    public string Name { get; }
    public string? BorderColor { get; }
    public bool Enabled { get; }

    public int ProcessCount
    {
        get => _processCount;
        set
        {
            if (_processCount == value) return;
            _processCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(DotBrush));
        }
    }

    public bool IsRunning => _processCount > 0;

    public bool Busy
    {
        get => _busy;
        set { if (_busy != value) { _busy = value; OnPropertyChanged(); } }
    }

    public string LastAction
    {
        get => _lastAction;
        set { if (_lastAction != value) { _lastAction = value; OnPropertyChanged(); } }
    }

    public string StatusText => IsRunning ? $"{ProcessCount} 个进程" : "未运行";

    public Brush DotBrush => IsRunning ? ColorUtil.Brush("#5BD98A") : ColorUtil.Brush("#4A5262");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

