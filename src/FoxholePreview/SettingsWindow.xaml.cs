using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using FoxholePreview.Interop;
using FoxholePreview.Model;
using Microsoft.Win32;

namespace FoxholePreview;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _source;
    private readonly ObservableCollection<SlotConfig> _slots = new();

    public SettingsWindow(AppSettings settings)
    {
        _source = settings;
        InitializeComponent();

        LoadFrom(settings);
        HotkeyList.ItemsSource = HotkeyCatalog.Build(settings, includeWhenDisabled: true)
            .Select(b => new { b.Gesture, b.Description })
            .ToList();
    }

    private void LoadFrom(AppSettings s)
    {
        PreviewWidthBox.Text = Fmt(s.PreviewWidth);
        PreviewHeightBox.Text = Fmt(s.PreviewHeight);
        OpacityBox.Text = Fmt(s.PreviewOpacity);
        PreviewTopmostCheck.IsChecked = s.PreviewTopmost;
        PreviewLabelsCheck.IsChecked = s.PreviewLabels;
        ZoomCheck.IsChecked = s.PreviewZoom;
        ZoomFactorBox.Text = Fmt(s.PreviewZoomFactor);
        SnapCheck.IsChecked = s.PreviewSnap;
        HideActiveCheck.IsChecked = s.HideActivePreview;
        HideOnBlurCheck.IsChecked = s.HidePreviewOnLostFocus;
        TopmostCheck.IsChecked = s.PanelTopmost;
        PanelCheck.IsChecked = s.SandboxPanelVisible;
        KeepAspectCheck.IsChecked = s.PreviewKeepAspect;
        SelectCaptureMode(s.CaptureMode);
        SelectByTag(ZoomAnchorBox, s.PreviewZoomAnchor);
        RefreshMsBox.Text = s.PreviewRefreshMs.ToString(CultureInfo.InvariantCulture);
        MinimizeInactiveCheck.IsChecked = s.MinimizeInactiveClients;

        _slots.Clear();
        foreach (var slot in s.Slots) _slots.Add(slot.Clone());
        SlotsList.ItemsSource = _slots;
        UpdateSlotCount();

        StartExeBox.Text = s.SbieStartExe;
        SteamExeBox.Text = s.SteamExe;
        GameExeBox.Text = s.GameExe;
        AppIdBox.Text = s.SteamAppId;
        LaunchArgsBox.Text = s.LaunchArguments;

        ProcessNamesBox.Text = string.Join(", ", s.ProcessNames);
        HotkeysCheck.IsChecked = s.HotkeysEnabled;
    }

    public void ApplyTo(AppSettings s)
    {
        s.PreviewWidth = Num(PreviewWidthBox, 160, 1200, s.PreviewWidth);
        s.PreviewHeight = Num(PreviewHeightBox, 90, 900, s.PreviewHeight);
        s.PreviewOpacity = Num(OpacityBox, 0.2, 1.0, s.PreviewOpacity);
        s.PreviewTopmost = PreviewTopmostCheck.IsChecked == true;
        s.PreviewLabels = PreviewLabelsCheck.IsChecked == true;
        s.PreviewZoom = ZoomCheck.IsChecked == true;
        s.PreviewZoomFactor = Num(ZoomFactorBox, 1.2, 4.0, s.PreviewZoomFactor);
        s.PreviewSnap = SnapCheck.IsChecked == true;
        s.HideActivePreview = HideActiveCheck.IsChecked == true;
        s.HidePreviewOnLostFocus = HideOnBlurCheck.IsChecked == true;
        s.PanelTopmost = TopmostCheck.IsChecked == true;
        s.SandboxPanelVisible = PanelCheck.IsChecked == true;
        s.PreviewKeepAspect = KeepAspectCheck.IsChecked == true;
        s.CaptureMode = GetCaptureMode();
        s.PreviewZoomAnchor = GetTag(ZoomAnchorBox, "NW");
        s.PreviewRefreshMs = (int)Num(RefreshMsBox, 300, 1500, s.PreviewRefreshMs);
        s.MinimizeInactiveClients = MinimizeInactiveCheck.IsChecked == true;

        s.SbieStartExe = StartExeBox.Text.Trim().Trim('"');
        s.SteamExe = SteamExeBox.Text.Trim().Trim('"');
        s.GameExe = GameExeBox.Text.Trim().Trim('"');
        s.SteamAppId = string.IsNullOrWhiteSpace(AppIdBox.Text) ? AppInfo.DefaultSteamAppId : AppIdBox.Text.Trim();
        s.LaunchArguments = string.IsNullOrWhiteSpace(LaunchArgsBox.Text)
            ? "/box:{box} /silent \"{steam}\" -applaunch {appid}"
            : LaunchArgsBox.Text.Trim();

        var names = ProcessNamesBox.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (names.Count == 0) names = AppInfo.DefaultProcessNames.ToList();
        s.ProcessNames = names;

        s.HotkeysEnabled = HotkeysCheck.IsChecked == true;
        s.Slots = _slots.Select(x => x.Clone()).ToList();
    }

    // ------------------------------------------------------------ slots

    private void UpdateSlotCount() => SlotCountText.Text = $"{_slots.Count} 个槽位";

    private void OnImportBoxes(object sender, RoutedEventArgs e)
    {
        var boxes = SandboxieService.GetBoxNames(forceReload: true);
        if (boxes.Count == 0)
        {
            MessageBox.Show(this, "没有从 Sandboxie.ini 读到启用的沙盘。", "导入沙盘", MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        int added = 0;
        foreach (var box in boxes)
        {
            if (_slots.Any(s => string.Equals(s.Box, box, StringComparison.OrdinalIgnoreCase))) continue;
            _slots.Add(new SlotConfig
            {
                Name = $"客户端 {_slots.Count + 1}",
                Box = box,
                Color = AppSettings.Palette(_slots.Count + 1),
            });
            added++;
        }

        UpdateSlotCount();
        SlotCountText.Text += added > 0 ? $"（新增 {added}）" : "（无新增）";
    }

    private void OnAddSlot(object sender, RoutedEventArgs e)
    {
        string box = SandboxieService.GetBoxNames()
            .FirstOrDefault(b => !_slots.Any(s => string.Equals(s.Box, b, StringComparison.OrdinalIgnoreCase))) ?? string.Empty;

        _slots.Add(new SlotConfig
        {
            Name = $"客户端 {_slots.Count + 1}",
            Box = box,
            Color = AppSettings.Palette(_slots.Count + 1),
        });
        UpdateSlotCount();
    }

    private void OnSlotRemove(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is SlotConfig slot)
        {
            _slots.Remove(slot);
            UpdateSlotCount();
        }
    }

    private void OnSlotUp(object sender, RoutedEventArgs e) => MoveSlot(sender, -1);

    private void OnSlotDown(object sender, RoutedEventArgs e) => MoveSlot(sender, +1);

    private void MoveSlot(object sender, int delta)
    {
        if (sender is not FrameworkElement element || element.DataContext is not SlotConfig slot) return;

        int index = _slots.IndexOf(slot);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _slots.Count) return;

        _slots.Move(index, target);
    }

    // ------------------------------------------------------------ browse

    private void OnBrowseStart(object sender, RoutedEventArgs e) =>
        BrowseInto(StartExeBox, "Sandboxie Start.exe|Start.exe|可执行文件|*.exe");

    private void OnBrowseSteam(object sender, RoutedEventArgs e) =>
        BrowseInto(SteamExeBox, "Steam|steam.exe|可执行文件|*.exe");

    private void OnBrowseGame(object sender, RoutedEventArgs e) =>
        BrowseInto(GameExeBox, "Foxhole|War.exe|可执行文件|*.exe");

    private void BrowseInto(TextBox box, string filter)
    {
        var dialog = new OpenFileDialog
        {
            Filter = filter + "|所有文件|*.*",
            CheckFileExists = true,
        };

        string current = box.Text.Trim();
        if (File.Exists(current))
            dialog.InitialDirectory = Path.GetDirectoryName(current);

        if (dialog.ShowDialog(this) == true) box.Text = dialog.FileName;
    }

    private void OnOpenSettingsFolder(object sender, RoutedEventArgs e) => OpenFolder(AppSettings.SettingsDirectory);

    private void OnOpenSandboxieFolder(object sender, RoutedEventArgs e)
    {
        string dir = Path.GetDirectoryName(StartExeBox.Text.Trim().Trim('"')) ?? string.Empty;

        if (!Directory.Exists(dir))
            dir = Path.GetDirectoryName(SandboxieService.IniPath) ?? string.Empty;

        if (!Directory.Exists(dir))
            dir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        if (Directory.Exists(dir)) OpenFolder(dir);
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }

    // ------------------------------------------------------------ footer

    private void OnResetDefaults(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "把界面和预览相关的设置恢复为默认值？（沙盘与路径设置保持不变）", "恢复默认",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var defaults = new AppSettings();
        PreviewWidthBox.Text = Fmt(defaults.PreviewWidth);
        PreviewHeightBox.Text = Fmt(defaults.PreviewHeight);
        OpacityBox.Text = Fmt(defaults.PreviewOpacity);
        PreviewTopmostCheck.IsChecked = defaults.PreviewTopmost;
        PreviewLabelsCheck.IsChecked = defaults.PreviewLabels;
        ZoomCheck.IsChecked = defaults.PreviewZoom;
        ZoomFactorBox.Text = Fmt(defaults.PreviewZoomFactor);
        SnapCheck.IsChecked = defaults.PreviewSnap;
        HideActiveCheck.IsChecked = defaults.HideActivePreview;
        HideOnBlurCheck.IsChecked = defaults.HidePreviewOnLostFocus;
        TopmostCheck.IsChecked = defaults.PanelTopmost;
        PanelCheck.IsChecked = defaults.SandboxPanelVisible;
        KeepAspectCheck.IsChecked = defaults.PreviewKeepAspect;
        SelectCaptureMode(defaults.CaptureMode);
        SelectByTag(ZoomAnchorBox, defaults.PreviewZoomAnchor);
        RefreshMsBox.Text = defaults.PreviewRefreshMs.ToString(CultureInfo.InvariantCulture);
        MinimizeInactiveCheck.IsChecked = defaults.MinimizeInactiveClients;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        ApplyTo(_source);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string Fmt(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static void SelectByTag(ComboBox box, string? tag)
    {
        string wanted = tag ?? string.Empty;

        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, wanted, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }

        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private static string GetTag(ComboBox box, string fallback) =>
        (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    private void SelectCaptureMode(string? mode) => SelectByTag(CaptureModeBox, string.IsNullOrWhiteSpace(mode) ? "auto" : mode);

    private string GetCaptureMode() => GetTag(CaptureModeBox, "auto");

    private void OnSlotHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not SlotConfig slot) return;

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Back or Key.Delete)
        {
            slot.Hotkey = string.Empty;
            box.Text = string.Empty;
            return;
        }

        if (!HotkeyParser.IsValidCombo(Keyboard.Modifiers, key)) return;

        slot.Hotkey = HotkeyParser.Format(Keyboard.Modifiers, key);
        box.Text = slot.Hotkey;
    }

    private static double Num(TextBox box, double min, double max, double fallback)
    {
        string text = box.Text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
            double.TryParse(text, out value))
            return Math.Clamp(value, min, max);

        return fallback;
    }
}

