using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using FoxholePreview.Interop;
using FoxholePreview.Model;
using FoxholePreview.Preview;
using FoxholePreview.Services;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace FoxholePreview;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ClientManager _manager;
    private readonly GlobalHotkeys _hotkeys = new();
    private PreviewManager? _previews;
    private WinForms.NotifyIcon? _tray;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;

        InitializeComponent();

        _manager = new ClientManager(settings);
        DataContext = _manager;

        RestoreWindowPlacement();

        _manager.Log += AppendLog;
        _manager.Changed += OnClientsChanged;
        _hotkeys.Pressed += OnHotkey;
        _hotkeys.RegisterFailed += binding => AppendLog($"热键 {binding.Gesture} 注册失败（可能被其他程序占用）");

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Topmost = _settings.PanelTopmost;
        SandboxPanel.Visibility = _settings.SandboxPanelVisible ? Visibility.Visible : Visibility.Collapsed;

        _previews = new PreviewManager(_settings);
        _previews.SetPanel(this);
        _previews.MenuRequested += OnPreviewMenu;

        _hotkeys.Install();
        ApplyHotkeys();

        InitializeTray();

        _manager.Start();
        AppendLog($"Sandboxie: {(_settings.SbieStartExe.Length > 0 ? _settings.SbieStartExe : "未找到 Start.exe，请到设置里指定")}");
        UpdateChrome();
    }

    // ------------------------------------------------------------ chrome

    private void OnClientsChanged()
    {
        _previews?.Sync(_manager.Tiles.ToList());
        WarnIfFullscreen();
        UpdateChrome();
    }

    private bool _fullscreenWarned;

    private void WarnIfFullscreen()
    {
        var fullscreen = _manager.Tiles.FirstOrDefault(t => t.IsFullscreen);

        if (fullscreen != null && !_fullscreenWarned)
        {
            _fullscreenWarned = true;
            AppendLog($"「{fullscreen.DisplayName}」是独占全屏：Windows 不允许任何悬浮预览置顶，缩略图也会是黑的。请把游戏改成「无边框窗口 / 窗口化」模式。");
        }
        else if (fullscreen == null)
        {
            _fullscreenWarned = false;
        }
    }

    private void UpdateChrome()
    {
        int running = _manager.Boxes.Count(b => b.IsRunning);
        SubtitleText.Text = $"{_manager.Tiles.Count} 个客户端  ·  {running}/{_manager.Boxes.Count} 沙盘运行中";
        EmptyHint.Visibility = _manager.Tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool previewVisible = _previews?.Visible ?? _settings.PreviewsVisible;
        PreviewToggle.IsChecked = previewVisible;
        PreviewToggle.ToolTip = previewVisible ? "预览窗：开（点击隐藏）" : "预览窗：关（点击显示）";

        StatusRight.Text = $"预览：{(previewVisible ? "开" : "关")}  ·  悬停放大：{(_settings.PreviewZoom ? "开" : "关")}  ·  悬停放大倍率：{_settings.PreviewZoomFactor:0.#}x";

        SandboxPathText.Text = string.IsNullOrWhiteSpace(_settings.SbieStartExe)
            ? "未找到 Sandboxie Start.exe"
            : _settings.SbieStartExe;
    }

    private void AppendLog(string message)
    {
        LogText.Text = message;
    }

    private void RestoreWindowPlacement()
    {
        if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop))
        {
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
        }
        else
        {
            Left = 60;
            Top = 60;
        }

        if (_settings.WindowWidth >= 400) Width = _settings.WindowWidth;
        if (_settings.WindowHeight >= 300) Height = _settings.WindowHeight;

        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
            _settings.WindowWidth = Width;
            _settings.WindowHeight = Height;
        }

        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        _settings.Save();

        _previews?.Dispose();
        _manager.Dispose();
        _hotkeys.Dispose();

        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
    }

    // ------------------------------------------------------------ toolbar

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        _manager.Refresh();
        AppendLog("已刷新窗口列表。");
    }

    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        _manager.TileWindows();
        AppendLog("已把所有游戏客户端平铺到主显示器。");
    }

    private void OnPreviewToggleAll(object sender, RoutedEventArgs e)
    {
        _previews?.ToggleVisible();
        UpdateChrome();
        AppendLog(_previews?.Visible == true ? "预览窗已显示。" : "预览窗已隐藏。");
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        Hide();
        AppendLog("已隐藏到托盘，按 Ctrl+Alt+\\ 或双击托盘图标恢复。");
    }

    private void OnAboutClick(object sender, RoutedEventArgs e) => ShowAbout();

    private void ShowAbout()
    {
        var about = new AboutWindow(_settings);

        if (IsVisible)
        {
            about.Owner = this;
            about.ShowDialog();
        }
        else
        {
            about.Show();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        // Release global hotkeys while the dialog captures new combinations.
        _hotkeys.Apply(Array.Empty<HotkeyBinding>());

        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            ApplyHotkeys();
            return;
        }

        dialog.ApplyTo(_settings);
        _settings.Save();

        Topmost = _settings.PanelTopmost;
        SandboxPanel.Visibility = _settings.SandboxPanelVisible ? Visibility.Visible : Visibility.Collapsed;

        _previews?.ApplySettings();
        _manager.RebuildBoxList();
        _manager.RebindAll();
        _manager.Refresh();
        ApplyHotkeys();
        UpdateChrome();
        AppendLog("设置已保存。");
    }

    private void ApplyHotkeys()
    {
        _hotkeys.Apply(HotkeyCatalog.Build(_settings));
    }

    // ------------------------------------------------------------ clients

    private void OnPreviewCheck(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox check || check.DataContext is not ClientTile tile) return;

        _previews?.SetPreviewEnabled(tile, check.IsChecked == true);
        UpdateChrome();
    }

    private void OnFocusClient(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is ClientTile tile)
            _manager.FocusTile(tile);
    }

    private void OnCloseClient(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not ClientTile tile) return;

        if (MessageBox.Show($"关闭 {tile.DisplayName}（{tile.BoxLabel}）的游戏窗口？", "关闭窗口",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            NativeMethods.PostMessage(tile.Hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    private void OnClientRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is ClientTile tile)
        {
            OpenClientMenu(tile);
            e.Handled = true;
        }
    }

    private void OnPreviewMenu(PreviewWindow window)
    {
        if (window.Tile != null) OpenClientMenu(window.Tile);
    }

    private void OpenClientMenu(ClientTile tile)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = this,
            Placement = PlacementMode.MousePoint,
        };

        var focus = new MenuItem
        {
            Header = "聚焦窗口",
            InputGestureText = tile.HotkeyText,
        };
        focus.Click += (_, _) => _manager.FocusTile(tile);
        menu.Items.Add(focus);

        var minimize = new MenuItem { Header = "最小化" };
        minimize.Click += (_, _) => WindowActions.Minimize(tile.Hwnd);
        menu.Items.Add(minimize);

        var preview = new MenuItem
        {
            Header = "显示浮动预览",
            IsCheckable = true,
            IsChecked = tile.PreviewOn,
        };
        preview.Click += (_, _) =>
        {
            _previews?.SetPreviewEnabled(tile, !tile.PreviewOn);
            UpdateChrome();
        };
        menu.Items.Add(preview);

        var reset = new MenuItem { Header = "把这个预览移到右上角" };
        reset.Click += (_, _) => _previews?.ResetPosition(tile);
        menu.Items.Add(reset);

        menu.Items.Add(new Separator());

        var bind = new MenuItem { Header = "绑定沙盘槽位", IsEnabled = false };
        menu.Items.Add(bind);

        foreach (var slot in _settings.Slots)
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(slot.Box) ? "  " + slot.Name : $"  {slot.Name}　{slot.Box}",
                IsCheckable = true,
                IsChecked = ReferenceEquals(tile.Slot, slot),
            };
            var captured = slot;
            item.Click += (_, _) =>
            {
                _manager.BindTile(tile, captured);
                AppendLog($"{tile.DisplayName} 已绑定到 {captured.Name}。");
            };
            menu.Items.Add(item);
        }

        if (_settings.Slots.Count > 0)
        {
            var unbind = new MenuItem { Header = "  解除绑定" };
            unbind.Click += (_, _) => _manager.BindTile(tile, null);
            menu.Items.Add(unbind);
        }

        menu.Items.Add(new Separator());

        var restart = new MenuItem { Header = "在本沙盘重启" };
        restart.Click += (_, _) =>
        {
            if (tile.Slot == null)
            {
                AppendLog("这个窗口没有绑定沙盘，无法重启。");
                return;
            }

            _manager.TerminateBox(tile.Slot.Box);
            Dispatcher.BeginInvoke(new Action(() => _manager.LaunchSlot(tile.Slot)),
                DispatcherPriority.Background);
        };
        menu.Items.Add(restart);

        var close = new MenuItem { Header = "关闭游戏窗口" };
        close.Click += (_, _) =>
        {
            if (MessageBox.Show($"关闭 {tile.DisplayName}（{tile.BoxLabel}）的游戏窗口？", "关闭窗口",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                NativeMethods.PostMessage(tile.Hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        };
        menu.Items.Add(close);

        var copy = new MenuItem { Header = "复制窗口信息" };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(tile.ToolTipText); } catch { }
        };
        menu.Items.Add(copy);

        menu.IsOpen = true;
    }

    // ------------------------------------------------------------ sandbox panel

    private void OnLaunchAllClick(object sender, RoutedEventArgs e)
    {
        _manager.LaunchAll();
        AppendLog("已对所有槽位发出启动请求。");
    }

    private void OnTerminateAllClick(object sender, RoutedEventArgs e)
    {
        var running = _manager.Boxes.Where(b => b.IsRunning).ToList();
        if (running.Count == 0)
        {
            AppendLog("没有正在运行的沙盘。");
            return;
        }

        if (MessageBox.Show($"结束这些沙盘里的所有进程？\n{string.Join("、", running.Select(b => b.Name))}",
                "结束全部", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        foreach (var box in running) _manager.TerminateBox(box.Name);
    }

    private void OnLaunchBoxClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not SandboxStatus box) return;

        var slot = _settings.Slots.FirstOrDefault(s => string.Equals(s.Box, box.Name, StringComparison.OrdinalIgnoreCase));
        if (slot == null)
        {
            AppendLog($"沙盘 {box.Name} 没有对应槽位，先在设置里导入。");
            return;
        }

        _manager.LaunchSlot(slot);
    }

    private void OnTerminateBoxClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not SandboxStatus box) return;

        if (MessageBox.Show($"结束沙盘 {box.Name} 内的所有进程？", "结束沙盘", MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _manager.TerminateBox(box.Name);
    }

    // ------------------------------------------------------------ hotkeys

    private void OnHotkey(int id)
    {
        if (id >= HotkeyCatalog.IdSlotFirst && id < HotkeyCatalog.IdSlotFirst + 10)
        {
            _manager.FocusSlotIndex(id - HotkeyCatalog.IdSlotFirst);
            return;
        }

        switch (id)
        {
            case HotkeyCatalog.IdPrev:
                _manager.Cycle(-1);
                break;
            case HotkeyCatalog.IdNext:
                _manager.Cycle(1);
                break;
            case HotkeyCatalog.IdToggleZoom:
                _previews?.ToggleVisible();
                UpdateChrome();
                break;
            case HotkeyCatalog.IdTogglePanel:
                TogglePanel();
                break;
            case HotkeyCatalog.IdTile:
                _manager.TileWindows();
                break;
            case HotkeyCatalog.IdMinimizeAll:
                _manager.MinimizeAll();
                break;
        }
    }

    private void TogglePanel()
    {
        if (IsVisible && IsActive)
        {
            Hide();
            return;
        }

        Show();
        WindowState = WindowState.Normal;
        Activate();
        Topmost = _settings.PanelTopmost;
    }

    // ------------------------------------------------------------ tray

    private void InitializeTray()
    {
        try
        {
            _tray = new WinForms.NotifyIcon
            {
                Text = AppInfo.Name,
                Icon = CreateTrayIcon(),
                Visible = true,
            };

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("显示面板", null, (_, _) => TogglePanel());
            menu.Items.Add("预览开关", null, (_, _) =>
            {
                _previews?.ToggleVisible();
                UpdateChrome();
            });
            menu.Items.Add("平铺游戏窗口", null, (_, _) => _manager.TileWindows());
            menu.Items.Add("设置…", null, (_, _) => OnSettingsClick(this, new RoutedEventArgs()));
            menu.Items.Add("帮助与关于…", null, (_, _) => ShowAbout());
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("退出", null, (_, _) => Close());

            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => TogglePanel();
        }
        catch
        {
            // tray is a convenience only
        }
    }

    private static Drawing.Icon CreateTrayIcon()
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.FromArgb(10, 14, 19));
            using var fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(76, 194, 255));
            g.FillEllipse(fill, 2, 2, 28, 28);
            using var font = new Drawing.Font("Segoe UI", 16, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
            using var textBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(8, 12, 16));
            g.DrawString("F", font, textBrush, 10.5f, 6f);
        }

        return Drawing.Icon.FromHandle(bitmap.GetHicon());
    }
}

