using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using FoxholePreview.Interop;

namespace FoxholePreview.Model;

public sealed class ClientTile : INotifyPropertyChanged
{
    private IntPtr _hwnd;
    private SlotConfig? _slot;
    private string _title = string.Empty;
    private bool _isForeground;
    private bool _isMinimized;
    private bool _isSandboxed;
    private int _ordinal;
    private double _thumbOpacity = 1.0;
    private int _processId;
    private string _processName = string.Empty;
    private bool _manuallyBound;
    private bool _previewOn = true;
    private string _hotkeyText = string.Empty;
    private bool _isHost;
    private bool _isFullscreen;

    public bool ManuallyBound
    {
        get => _manuallyBound;
        set => _manuallyBound = value;
    }

    public IntPtr Hwnd
    {
        get => _hwnd;
        private set { if (_hwnd != value) { _hwnd = value; OnPropertyChanged(); } }
    }

    public SlotConfig? Slot
    {
        get => _slot;
        private set
        {
            if (ReferenceEquals(_slot, value)) return;
            _slot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(BoxLabel));
            OnPropertyChanged(nameof(Accent));
            OnPropertyChanged(nameof(AccentSoft));
        }
    }

    public string Title
    {
        get => _title;
        private set { if (_title != value) { _title = value; OnPropertyChanged(); } }
    }

    public bool IsForeground
    {
        get => _isForeground;
        private set
        {
            if (_isForeground == value) return;
            _isForeground = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    public bool IsMinimized
    {
        get => _isMinimized;
        private set
        {
            if (_isMinimized == value) return;
            _isMinimized = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    public bool IsSandboxed
    {
        get => _isSandboxed;
        private set { if (_isSandboxed != value) { _isSandboxed = value; OnPropertyChanged(); } }
    }

    /// <summary>True when the window belongs to a process that is not inside any Sandboxie box.</summary>
    public bool IsHost
    {
        get => _isHost;
        set
        {
            if (_isHost == value) return;
            _isHost = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(BoxLabel));
            OnPropertyChanged(nameof(Accent));
            OnPropertyChanged(nameof(AccentSoft));
        }
    }

    /// <summary>Exclusive/borderless fullscreen: previews cannot be drawn above it.</summary>
    public bool IsFullscreen
    {
        get => _isFullscreen;
        private set
        {
            if (_isFullscreen == value) return;
            _isFullscreen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    public int Ordinal
    {
        get => _ordinal;
        set
        {
            if (_ordinal == value) return;
            _ordinal = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OrdinalText));
            OnPropertyChanged(nameof(BorderBrush));
        }
    }

    public double ThumbOpacity
    {
        get => _thumbOpacity;
        set { if (Math.Abs(_thumbOpacity - value) > 0.001) { _thumbOpacity = value; OnPropertyChanged(); } }
    }

    /// <summary>Whether this client gets a floating preview window (persisted per slot).</summary>
    public bool PreviewOn
    {
        get => _previewOn;
        set
        {
            if (_previewOn == value) return;
            _previewOn = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Gesture shown next to the client, e.g. "Ctrl+Alt+2".</summary>
    public string HotkeyText
    {
        get => _hotkeyText;
        set
        {
            if (_hotkeyText == value) return;
            _hotkeyText = value ?? string.Empty;
            OnPropertyChanged();
        }
    }

    public int ProcessId
    {
        get => _processId;
        private set { if (_processId != value) { _processId = value; OnPropertyChanged(); OnPropertyChanged(nameof(ToolTipText)); } }
    }

    public string ProcessName
    {
        get => _processName;
        private set { if (_processName != value) { _processName = value; OnPropertyChanged(); OnPropertyChanged(nameof(ToolTipText)); } }
    }

    public string DisplayName => Slot?.Name ?? (IsHost ? "主机" : "未绑定");
    public string BoxLabel => Slot == null ? (IsHost ? "未沙盘" : "—") : (string.IsNullOrWhiteSpace(Slot.Box) ? "手动" : Slot.Box);
    public string OrdinalText => Ordinal > 0 ? Ordinal.ToString() : string.Empty;

    public string StatusText => IsFullscreen ? "独占全屏" : IsMinimized ? "已最小化" : IsForeground ? "当前窗口" : "在线";

    public string ToolTipText =>
        $"{Title}\nPID {ProcessId} · {ProcessName}.exe" + (IsSandboxed ? " · 沙盘内" : string.Empty);

    public Brush Accent => ColorUtil.Brush(Slot?.Color ?? (IsHost ? "#6B7280" : "#4CC2FF"));

    public Brush AccentSoft => ColorUtil.Brush(Slot?.Color ?? (IsHost ? "#6B7280" : "#4CC2FF"), 0.35);

    public Brush BorderBrush => IsForeground
        ? Accent
        : ColorUtil.Brush("#232A36");

    public void Update(GameWindow window)
    {
        Hwnd = window.Hwnd;
        ProcessId = window.ProcessId;
        ProcessName = window.ProcessName;
        Title = window.ShortTitle;
        IsMinimized = window.IsMinimized;
        IsSandboxed = window.IsSandboxed;
        IsFullscreen = window.IsFullscreen;
        IsForeground = window.IsForeground;
    }

    internal void SetSlot(SlotConfig? slot) => Slot = slot;

    public void RefreshVisuals() 
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(BorderBrush));
        OnPropertyChanged(nameof(Accent));
        OnPropertyChanged(nameof(AccentSoft));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(BoxLabel));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal static class ColorUtil
{
    private static readonly Dictionary<(string, double), Brush> Cache = new();

    public static Brush Brush(string hex, double alpha = 1.0)
    {
        var key = (hex ?? string.Empty, alpha);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        Brush brush;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            if (alpha < 1.0) color.A = (byte)(255 * Math.Clamp(alpha, 0, 1));
            var solid = new SolidColorBrush(color);
            solid.Freeze();
            brush = solid;
        }
        catch
        {
            brush = Brushes.Transparent;
        }

        lock (Cache) Cache[key] = brush;
        return brush;
    }
}

