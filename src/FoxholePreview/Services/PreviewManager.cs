using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FoxholePreview.Interop;
using FoxholePreview.Model;
using FoxholePreview.Preview;

namespace FoxholePreview.Services;

/// <summary>
/// Owns one floating <see cref="PreviewWindow"/> per game client: lifetime, placement,
/// per-window state and the periodic DWM thumbnail refresh (same idea as EVE-O Preview).
/// </summary>
public sealed class PreviewManager : IDisposable
{
    private readonly AppSettings _settings;
    private readonly Dictionary<IntPtr, PreviewWindow> _windows = new();
    private readonly DispatcherTimer _timer;
    private readonly object _sync = new();

    private int _tick;
    private int _lostFocusTicks;
    private IntPtr _panelHandle;
    private Window? _panel;
    private IReadOnlyList<ClientTile> _tiles = Array.Empty<ClientTile>();
    private bool _disposed;

    public bool Visible { get; private set; }

    public event Action<PreviewWindow>? MenuRequested;

    public PreviewManager(AppSettings settings)
    {
        _settings = settings;
        Visible = settings.PreviewsVisible;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.PreviewRefreshMs, 300, 1500)),
        };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void SetPanelHandle(IntPtr hwnd) => _panelHandle = hwnd;

    public void SetPanel(Window panel)
    {
        _panel = panel;
        _panelHandle = new WindowInteropHelper(panel).Handle;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();

        foreach (var window in _windows.Values)
        {
            SaveGeometry(window);
            try { window.Close(); } catch { }
        }

        _windows.Clear();
    }

    // ------------------------------------------------------------ lifetime

    public void Sync(IReadOnlyList<ClientTile> tiles)
    {
        if (_disposed) return;
        _tiles = tiles;

        foreach (var entry in _windows.ToList())
        {
            if (tiles.All(t => t.Hwnd != entry.Key))
            {
                SaveGeometry(entry.Value);
                try { entry.Value.Close(); } catch { }
                _windows.Remove(entry.Key);
            }
        }

        foreach (var tile in tiles)
        {
            tile.PreviewOn = IsPreviewAllowed(tile);

            if (_windows.TryGetValue(tile.Hwnd, out var existing))
            {
                existing.UpdateTile(tile);
                continue;
            }

            var window = CreateWindow(tile);
            _windows[tile.Hwnd] = window;
        }

        ApplyVisibility();
    }

    private bool IsPreviewAllowed(ClientTile tile)
    {
        string? key = KeyFor(tile);
        return key == null || !_settings.HiddenPreviews.Contains(key);
    }

    private PreviewWindow CreateWindow(ClientTile tile)
    {
        var window = new PreviewWindow();
        window.UpdateTile(tile);
        window.ApplySettings(_settings);
        PlaceWindow(window, tile);

        window.ActivateRequested += w =>
        {
            if (w.Tile != null) WindowActions.Focus(w.Tile.Hwnd);
        };
        window.MinimizeRequested += w =>
        {
            if (w.Tile != null) WindowActions.Minimize(w.Tile.Hwnd);
        };
        window.ContextMenuRequested += w => MenuRequested?.Invoke(w);
        window.GeometryCommitted += w =>
        {
            Snap(w);
            SaveGeometry(w);
        };

        window.Show();
        window.SetThumbnail(tile.Hwnd, true);
        window.SetState(tile.IsForeground, tile.IsMinimized, OpacityFor(tile));

        return window;
    }

    private void PlaceWindow(PreviewWindow window, ClientTile tile)
    {
        string? key = KeyFor(tile);
        if (key != null && _settings.PreviewLayout.TryGetValue(key, out var rect) &&
            rect.Width > 80 && rect.Height > 60)
        {
            window.SetBounds(rect.Left, rect.Top, rect.Width, rect.Height);
            return;
        }

        var work = WorkArea();
        double gap = 10;
        double width = window.Width;
        double height = window.Height;

        int perColumn = Math.Max(1, (int)((work.Height - 24) / (height + gap)));
        int index = _windows.Count;
        int column = index / perColumn;
        int row = index % perColumn;

        double left = work.Right - width - 12 - column * (width + gap);
        double top = work.Top + 12 + row * (height + gap);

        window.SetBounds(Math.Max(work.Left, left), Math.Max(work.Top, top), width, height);
    }

    // ------------------------------------------------------------ state

    private void Tick()
    {
        if (_disposed || _windows.Count == 0) return;

        _tick++;
        bool forceRefresh = _tick % 2 == 0;

        foreach (var window in _windows.Values)
        {
            if (window.Tile == null) continue;

            window.SetThumbnail(window.Tile.Hwnd, forceRefresh);
            window.SetState(window.Tile.IsForeground, window.Tile.IsMinimized, OpacityFor(window.Tile));
        }

        // Fullscreen games can push themselves into the topmost band; re-assert ours
        // every ~2 seconds so previews stay visible above normal windows.
        if (_settings.PreviewTopmost && _tick % 4 == 0)
        {
            foreach (var window in _windows.Values)
            {
                if (window.IsVisible) window.BringToTop();
            }
        }

        ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        if (_disposed) return;

        bool showAll = Visible;
        if (showAll && _settings.HidePreviewOnLostFocus)
        {
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            bool relevant = IsRelevantWindow(foreground);

            if (!relevant)
            {
                _lostFocusTicks++;
                if (_lostFocusTicks >= 2) showAll = false;
            }
            else
            {
                _lostFocusTicks = 0;
            }
        }
        else
        {
            _lostFocusTicks = 0;
        }

        foreach (var window in _windows.Values)
        {
            if (window.Tile == null) continue;

            bool show = showAll
                        && window.Tile.PreviewOn
                        && !(_settings.HideActivePreview && window.Tile.IsForeground);

            if (show)
            {
                if (!window.IsVisible) window.Show();
            }
            else if (window.IsVisible)
            {
                window.Hide();
            }
        }
    }

    private bool IsRelevantWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (hwnd == _panelHandle) return true;
        if (_tiles.Any(t => t.Hwnd == hwnd)) return true;
        return _windows.Values.Any(w => w.WindowHandle == hwnd);
    }

    private double OpacityFor(ClientTile tile) =>
        tile.IsForeground ? 1.0 : Math.Clamp(_settings.PreviewOpacity, 0.2, 1.0);

    // ------------------------------------------------------------ actions

    public void SetVisible(bool visible)
    {
        Visible = visible;
        _settings.PreviewsVisible = visible;
        _settings.Save();
        ApplyVisibility();
    }

    public void ToggleVisible() => SetVisible(!Visible);

    public void SetPreviewEnabled(ClientTile tile, bool enabled)
    {
        tile.PreviewOn = enabled;

        string? key = KeyFor(tile);
        if (key != null)
        {
            if (enabled) _settings.HiddenPreviews.Remove(key);
            else if (!_settings.HiddenPreviews.Contains(key)) _settings.HiddenPreviews.Add(key);

            _settings.Save();
        }

        ApplyVisibility();
    }

    public void ApplySettings()
    {
        Visible = _settings.PreviewsVisible;
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.PreviewRefreshMs, 300, 1500));

        foreach (var window in _windows.Values)
        {
            window.ApplySettings(_settings);
            if (window.Tile != null) window.UpdateTile(window.Tile);
        }
    }

    public void ResetPositions()
    {
        _settings.PreviewLayout.Clear();
        _settings.Save();

        double offset = 0;
        var work = WorkArea();

        foreach (var window in _windows.Values)
        {
            window.ApplySettings(_settings);
            window.Left = work.Right - window.Width - 12;
            window.Top = work.Top + 12 + offset;
            offset += window.Height + 10;
        }
    }

    public void ResetPosition(ClientTile tile)
    {
        if (!_windows.TryGetValue(tile.Hwnd, out var window)) return;

        var work = WorkArea();
        window.Left = work.Right - window.Width - 12;
        window.Top = work.Top + 12;
        Snap(window);
        SaveGeometry(window);
    }

    private void Snap(PreviewWindow window)
    {
        if (!_settings.PreviewSnap) return;

        const double threshold = 12;
        var work = window.WorkArea;
        double left = window.Left;
        double top = window.Top;

        if (Math.Abs(left - work.Left) < threshold) left = work.Left;
        if (Math.Abs(top - work.Top) < threshold) top = work.Top;
        if (Math.Abs(work.Right - (left + window.Width)) < threshold) left = work.Right - window.Width;
        if (Math.Abs(work.Bottom - (top + window.Height)) < threshold) top = work.Bottom - window.Height;

        foreach (var other in _windows.Values)
        {
            if (ReferenceEquals(other, window) || !other.IsVisible) continue;

            if (Math.Abs(other.Left - (left + window.Width)) < threshold) left = other.Left - window.Width;
            if (Math.Abs(other.Left + other.Width - left) < threshold) left = other.Left + other.Width;
            if (Math.Abs(other.Top - (top + window.Height)) < threshold) top = other.Top - window.Height;
            if (Math.Abs(other.Top + other.Height - top) < threshold) top = other.Top + other.Height;
        }

        window.Left = Math.Max(work.Left, left);
        window.Top = Math.Max(work.Top, top);
    }

    private void SaveGeometry(PreviewWindow window)
    {
        if (window.Tile == null) return;

        string? key = KeyFor(window.Tile);
        if (key == null) return;

        _settings.PreviewLayout[key] = new WindowRect
        {
            Left = (int)Math.Round(window.Left),
            Top = (int)Math.Round(window.Top),
            Width = (int)Math.Round(window.Width),
            Height = (int)Math.Round(window.Height),
        };

        _settings.Save();
    }

    private static string? KeyFor(ClientTile tile) => tile.Slot?.Id;

    private Rect WorkArea()
    {
        if (_panel == null) return SystemParameters.WorkArea;

        var dpi = VisualTreeHelper.GetDpi(_panel);
        var monitor = NativeMethods.MonitorFromWindow(_panelHandle, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>(),
        };

        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return SystemParameters.WorkArea;

        double sx = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;

        return new Rect(
            info.rcWork.Left / sx,
            info.rcWork.Top / sy,
            info.rcWork.Width / sx,
            info.rcWork.Height / sy);
    }
}


