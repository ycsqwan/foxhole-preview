using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FoxholePreview.Interop;
using FoxholePreview.Model;

namespace FoxholePreview.Preview;

/// <summary>
/// A borderless top-level window that shows one live DWM thumbnail of a game client.
/// The thumbnail is registered on this window's own HWND (not a child), which is what
/// EVE-O Preview does and the only reliable way to get DWM to paint it.
/// </summary>
public partial class PreviewWindow : Window
{
    private const double BorderDip = 2;
    private const double LabelDip = 22;
    private const double MinWidthDip = 140;
    private const double MinHeightDip = 96;
    private const double DragThresholdPx = 3;

    private static readonly Brush InactiveBorder = MakeBrush("#C8C8C8");
    private static readonly Brush ActiveLabelBg = MakeBrush("#EAF3FB");
    private static readonly Brush IdleLabelBg = MakeBrush("#F0F0F0");
    private static readonly Brush TextBright = MakeBrush("#333333");
    private static readonly Brush TextDim = MakeBrush("#666666");
    private static readonly Brush TextFaint = MakeBrush("#888888");
    private static readonly Brush HintBrush = MakeBrush("#888888");

    private readonly DwmThumbnail _thumbnail = new();
    private readonly DispatcherTimer _captureTimer;
    private readonly DispatcherTimer _hoverTimer;

    private IntPtr _hwnd;
    private IntPtr _source;

    private double _baseWidth = 324;
    private double _baseHeight = 208;
    private double _restLeft;
    private double _restTop;
    private double _thumbOpacity = 1.0;
    private bool _zoomed;
    private bool _active;

    private bool _keepAspect = true;
    private string _captureMode = "auto";
    private bool _fallbackActive;
    private bool _captureBusy;

    private bool _pressed;
    private bool _rightPressed;
    private bool _moved;
    private NativeMethods.POINT _pressPoint;
    private double _pressLeft;
    private double _pressTop;
    private double _pressWidth;
    private double _pressHeight;
    private double _dpiX = 1;
    private double _dpiY = 1;
    private bool _zoomEnabled = true;
    private double _zoomFactor = 2.0;
    private string _zoomAnchor = "NW";
    private bool _zoomBlocked;

    public ClientTile? Tile { get; private set; }
    public bool IsZoomed => _zoomed;
    public IntPtr WindowHandle => _hwnd;
    public Rect WorkArea => GetWorkArea();

    public event Action<PreviewWindow>? ActivateRequested;
    public event Action<PreviewWindow>? MinimizeRequested;
    public event Action<PreviewWindow>? ContextMenuRequested;
    public event Action<PreviewWindow>? GeometryCommitted;

    public PreviewWindow()
    {
        InitializeComponent();

        _captureTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _captureTimer.Tick += (_, _) => CaptureOnce();

        _hoverTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        _hoverTimer.Tick += (_, _) => CheckHover();
        _hoverTimer.Start();

        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => UpdateThumbnail();
        LocationChanged += (_, _) => UpdateThumbnail();
        Closed += (_, _) =>
        {
            _captureTimer.Stop();
            _hoverTimer.Stop();
            _thumbnail.Dispose();
        };
    }

    private static Brush MakeBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        int ex = (int)NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)ex);

        UpdateThumbnail();
    }

    // ------------------------------------------------------------ model

    public void UpdateTile(ClientTile tile)
    {
        Tile = tile;

        NameText.Text = tile.DisplayName;
        BoxText.Text = tile.BoxLabel;
        Dot.Fill = tile.Accent;

        if (_source != tile.Hwnd)
        {
            _source = tile.Hwnd;
            _thumbnail.Dispose();
            StopFallback();
            SetThumbnail(tile.Hwnd, true);
        }

        UpdateState();
    }

    public void ApplySettings(AppSettings settings)
    {
        Topmost = settings.PreviewTopmost;
        LabelBar.Visibility = settings.PreviewLabels ? Visibility.Visible : Visibility.Collapsed;
        LabelRow.Height = new GridLength(settings.PreviewLabels ? LabelDip : 0);

        _keepAspect = settings.PreviewKeepAspect;
        _zoomEnabled = settings.PreviewZoom;
        _zoomFactor = Math.Clamp(settings.PreviewZoomFactor, 1.1, 4.0);
        _zoomAnchor = string.IsNullOrWhiteSpace(settings.PreviewZoomAnchor) ? "NW" : settings.PreviewZoomAnchor;

        if (!_zoomEnabled && _zoomed) ZoomOut();

        string newMode = string.IsNullOrWhiteSpace(settings.CaptureMode) ? "auto" : settings.CaptureMode;
        bool modeChanged = !string.Equals(newMode, _captureMode, StringComparison.OrdinalIgnoreCase);
        _captureMode = newMode;

        double width = Math.Clamp(settings.PreviewWidth, 160, 1200) + BorderDip * 2;
        double height = Math.Clamp(settings.PreviewHeight, 90, 900)
                        + (settings.PreviewLabels ? LabelDip : 0)
                        + BorderDip * 2;
        SetBaseSize(width, height);

        if (modeChanged)
        {
            _thumbnail.Dispose();
            StopFallback();
            if (_source != IntPtr.Zero) SetThumbnail(_source, true);
        }

        UpdateThumbnail();
    }

    public void SetBaseSize(double width, double height)
    {
        _baseWidth = Math.Max(MinWidthDip, width);
        _baseHeight = Math.Max(MinHeightDip, height);

        if (_zoomed) return;

        Width = _baseWidth;
        Height = _baseHeight;
        UpdateThumbnail();
    }

    public void SetState(bool active, bool minimized, double opacity)
    {
        _active = active;
        _thumbOpacity = Math.Clamp(opacity, 0.05, 1.0);

        UpdateState();
        UpdateThumbnail();
    }

    private void UpdateState()
    {
        if (Tile == null) return;

        StateText.Text = Tile.IsMinimized ? "已最小化" : _active ? "当前" : string.Empty;
        StateText.Foreground = Tile.IsMinimized ? TextFaint : TextDim;

        Frame.BorderBrush = _active ? Tile.Accent : InactiveBorder;
        LabelBar.Background = _active ? ActiveLabelBg : IdleLabelBg;

        NameText.Foreground = Tile.IsMinimized ? TextFaint : _active ? TextBright : TextDim;
        BoxText.Foreground = TextFaint;

        FullscreenBadge.Visibility = Tile.IsFullscreen ? Visibility.Visible : Visibility.Collapsed;

        bool showHint = Tile.IsMinimized || _source == IntPtr.Zero;
        Hint.Text = Tile.IsMinimized ? "已最小化" : "未连接";
        Hint.Foreground = HintBrush;
        Hint.Visibility = showHint && !_fallbackActive ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------ thumbnail (DWM)

    public void SetThumbnail(IntPtr source, bool forceRefresh)
    {
        if (_hwnd == IntPtr.Zero) return;

        if (source == IntPtr.Zero)
        {
            _source = IntPtr.Zero;
            _thumbnail.Dispose();
            StopFallback();
            UpdateState();
            return;
        }

        bool sourceChanged = _source != source;
        _source = source;

        if (string.Equals(_captureMode, "force", StringComparison.OrdinalIgnoreCase))
        {
            _thumbnail.Dispose();
            StartFallback();
            return;
        }

        if (sourceChanged || forceRefresh || !_thumbnail.IsValid)
        {
            _thumbnail.Dispose();
            if (!_thumbnail.Register(_hwnd, source))
            {
                if (string.Equals(_captureMode, "auto", StringComparison.OrdinalIgnoreCase))
                    StartFallback();
                return;
            }
        }

        StopFallback();
        UpdateThumbnail();
    }

    private void UpdateThumbnail()
    {
        if (_hwnd == IntPtr.Zero || _source == IntPtr.Zero) return;
        if (_fallbackActive) return;
        if (!_thumbnail.IsValid) return;
        if (!NativeMethods.IsWindow(_source)) return;
        if (ThumbArea.ActualWidth < 1 || ThumbArea.ActualHeight < 1) return;

        try
        {
            var topLeft = ThumbArea.PointToScreen(new Point(0, 0));
            var bottomRight = ThumbArea.PointToScreen(new Point(ThumbArea.ActualWidth, ThumbArea.ActualHeight));
            var origin = new NativeMethods.POINT { X = 0, Y = 0 };
            NativeMethods.ClientToScreen(_hwnd, ref origin);

            int left = (int)Math.Round(topLeft.X) - origin.X;
            int top = (int)Math.Round(topLeft.Y) - origin.Y;
            int right = (int)Math.Round(bottomRight.X) - origin.X;
            int bottom = (int)Math.Round(bottomRight.Y) - origin.Y;

            int width = right - left;
            int height = bottom - top;
            if (width < 1 || height < 1) return;

            var dest = new NativeMethods.RECT { Left = left, Top = top, Right = right, Bottom = bottom };

            // DWM stretches the source into the destination rectangle, so a letterboxed
            // destination is what keeps the game's aspect ratio intact.
            if (_keepAspect && NativeMethods.GetClientRect(_source, out var sourceRect) &&
                sourceRect.Width > 0 && sourceRect.Height > 0)
            {
                double scale = Math.Min(width / (double)sourceRect.Width, height / (double)sourceRect.Height);
                int fitWidth = Math.Max(1, (int)Math.Round(sourceRect.Width * scale));
                int fitHeight = Math.Max(1, (int)Math.Round(sourceRect.Height * scale));
                int x = left + (width - fitWidth) / 2;
                int y = top + (height - fitHeight) / 2;

                dest = new NativeMethods.RECT
                {
                    Left = x,
                    Top = y,
                    Right = x + fitWidth,
                    Bottom = y + fitHeight,
                };
            }

            _thumbnail.Update(dest, _thumbOpacity, IsVisible);
        }
        catch
        {
            // window is being torn down
        }
    }

    // ------------------------------------------------------------ thumbnail (capture fallback)

    private void StartFallback()
    {
        if (!_fallbackActive)
        {
            _fallbackActive = true;
            FallbackImage.Visibility = Visibility.Visible;
            Hint.Visibility = Visibility.Collapsed;
            CaptureBadge.Visibility = Visibility.Visible;
            _captureTimer.Start();
        }

        CaptureOnce();
    }

    private void StopFallback()
    {
        if (!_fallbackActive) return;

        _fallbackActive = false;
        _captureTimer.Stop();
        FallbackImage.Source = null;
        FallbackImage.Visibility = Visibility.Collapsed;
        CaptureBadge.Visibility = Visibility.Collapsed;
    }

    private void CaptureOnce()
    {
        if (!_fallbackActive || _captureBusy) return;
        if (!IsVisible) return;

        var source = _source;
        if (source == IntPtr.Zero || !NativeMethods.IsWindow(source)) return;

        _captureBusy = true;

        Task.Run(() => WindowCapture.Capture(source)).ContinueWith(task =>
        {
            _captureBusy = false;
            if (!task.IsCompletedSuccessfully) return;

            var image = task.Result;
            if (image == null || source != _source) return;

            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_fallbackActive && source == _source)
                        FallbackImage.Source = image;
                }));
            }
            catch
            {
                // dispatcher already shut down
            }
        }, TaskScheduler.Default);
    }

    // ------------------------------------------------------------ zoom

    public void ZoomIn(double factor, string anchor)
    {
        if (_zoomed || factor < 1.05) return;

        factor = Math.Clamp(factor, 1.1, 4.0);

        double oldWidth = Width;
        double oldHeight = Height;
        double newWidth = _baseWidth * factor;
        double newHeight = _baseHeight * factor;
        double left = Left;
        double top = Top;

        _restLeft = Left;
        _restTop = Top;

        switch ((anchor ?? "NW").ToUpperInvariant())
        {
            case "N":
                left -= (newWidth - oldWidth) / 2;
                break;
            case "NE":
                left -= newWidth - oldWidth;
                break;
            case "W":
                top -= (newHeight - oldHeight) / 2;
                break;
            case "C":
                left -= (newWidth - oldWidth) / 2;
                top -= (newHeight - oldHeight) / 2;
                break;
            case "E":
                left -= newWidth - oldWidth;
                top -= (newHeight - oldHeight) / 2;
                break;
            case "SW":
                top -= newHeight - oldHeight;
                break;
            case "S":
                left -= (newWidth - oldWidth) / 2;
                top -= newHeight - oldHeight;
                break;
            case "SE":
                left -= newWidth - oldWidth;
                top -= newHeight - oldHeight;
                break;
            default: // NW
                break;
        }

        _zoomed = true;
        Width = newWidth;
        Height = newHeight;
        Left = left;
        Top = top;
        ClampToWorkArea();
        UpdateThumbnail();
    }

    public void ZoomOut()
    {
        if (!_zoomed) return;

        _zoomed = false;
        Width = _baseWidth;
        Height = _baseHeight;
        Left = _restLeft;
        Top = _restTop;
        ClampToWorkArea();
        UpdateThumbnail();
    }

    private void ClampToWorkArea()
    {
        var work = GetWorkArea();
        if (Width > work.Width) Width = work.Width;
        if (Height > work.Height) Height = work.Height;

        if (Left + Width > work.Right) Left = Math.Max(work.Left, work.Right - Width);
        if (Top + Height > work.Bottom) Top = Math.Max(work.Top, work.Bottom - Height);
        if (Left < work.Left) Left = work.Left;
        if (Top < work.Top) Top = work.Top;
    }

    private Rect GetWorkArea()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var monitor = NativeMethods.MonitorFromWindow(_hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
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

    // ------------------------------------------------------------ mouse

    /// <summary>
    /// Hover zoom is driven by polling instead of MouseEnter/MouseLeave: moving or resizing
    /// the window under the cursor makes WPF fire spurious leave/enter pairs, which used to
    /// leave the preview stuck zoomed (or flickering) at the edges.
    /// </summary>
    private void CheckHover()
    {
        if (_hwnd == IntPtr.Zero || Tile == null || !IsVisible)
        {
            if (_zoomed && !_pressed) ZoomOut();
            return;
        }

        if (_pressed) return;

        if (!_zoomEnabled)
        {
            if (_zoomed) ZoomOut();
            return;
        }

        if (!NativeMethods.GetCursorPos(out var cursor)) return;

        IntPtr under = NativeMethods.WindowFromPoint(cursor);
        bool inside = under == _hwnd;

        if (inside)
        {
            if (!_zoomBlocked && !_zoomed) ZoomIn(_zoomFactor, _zoomAnchor);
        }
        else
        {
            // Require leaving the preview before it may zoom again (avoids popping while
            // the user is still looking at the size they just dragged out).
            _zoomBlocked = false;
            if (_zoomed) ZoomOut();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount > 1) return;
        BeginPress(false);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        BeginPress(true);
        e.Handled = true;
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed) return;

        NativeMethods.GetCursorPos(out var point);
        int dx = point.X - _pressPoint.X;
        int dy = point.Y - _pressPoint.Y;

        if (!_moved && Math.Abs(dx) + Math.Abs(dy) < DragThresholdPx) return;
        _moved = true;

        if (_rightPressed)
        {
            Width = Math.Max(MinWidthDip, _pressWidth + dx / _dpiX);
            Height = Math.Max(MinHeightDip, _pressHeight + dy / _dpiY);
        }
        else
        {
            Left = _pressLeft + dx / _dpiX;
            Top = _pressTop + dy / _dpiY;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndPress(false, e);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        EndPress(true, e);
    }

    private void OnGripDown(object sender, MouseButtonEventArgs e)
    {
        BeginPress(true);
        e.Handled = true;
    }

    private void BeginPress(bool right)
    {
        // EVE-O does the same: drop the hover zoom before a manual move/resize so the
        // geometry the user is editing is the real base geometry, not the zoomed one.
        if (_zoomed) ZoomOut();

        NativeMethods.GetCursorPos(out _pressPoint);
        _pressed = true;
        _moved = false;
        _rightPressed = right;

        _pressLeft = Left;
        _pressTop = Top;
        _pressWidth = Width;
        _pressHeight = Height;

        var dpi = VisualTreeHelper.GetDpi(this);
        _dpiX = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        _dpiY = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;

        BringToTop();
        try { CaptureMouse(); } catch { }
    }

    private void EndPress(bool right, MouseButtonEventArgs e)
    {
        if (!_pressed) return;

        _pressed = false;
        try { ReleaseMouseCapture(); } catch { }

        if (!_moved)
        {
            if (right)
            {
                ContextMenuRequested?.Invoke(this);
            }
            else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                MinimizeRequested?.Invoke(this);
            }
            else
            {
                ActivateRequested?.Invoke(this);
            }

            e.Handled = true;
            return;
        }

        // A manual resize becomes the new rest geometry, so hover zoom restores to it.
        if (!_zoomed)
        {
            _baseWidth = Width;
            _baseHeight = Height;
        }

        _zoomBlocked = true;
        GeometryCommitted?.Invoke(this);
        e.Handled = true;
    }

    public void BringToTop()
    {
        if (_hwnd == IntPtr.Zero) return;

        IntPtr insertAfter = Topmost ? new IntPtr(-1) : IntPtr.Zero;
        NativeMethods.SetWindowPos(_hwnd, insertAfter, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public void SetBounds(double left, double top, double width, double height)
    {
        SetBaseSize(width, height);
        Left = left;
        Top = top;
        UpdateThumbnail();
    }
}


