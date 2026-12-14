using System.Diagnostics;
using System.IO;
using System.Windows;
using FoxholePreview.Interop;
using FoxholePreview.Model;

namespace FoxholePreview;

public partial class AboutWindow : Window
{
    private readonly AppSettings _settings;

    public AboutWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        Title = "帮助与关于 — " + AppInfo.Name;
        TitleText.Text = AppInfo.Name;
        TaglineText.Text = AppInfo.Tagline;
        VersionText.Text = $"版本 {AppInfo.Version}";
        SettingsPathText.Text = $"配置文件：{settings.SettingsPath}";
        FooterText.Text = $"{AppInfo.Name} {AppInfo.Version} · 关闭此窗口不会退出程序；如需退出请使用面板的「隐藏」后从托盘菜单退出，或直接关闭主面板。";

        HotkeyList.ItemsSource = HotkeyCatalog.Build(settings, includeWhenDisabled: true)
            .Select(b => new { b.Gesture, b.Description })
            .ToList();

        ReadmeButton.Visibility = AppInfo.FindReadme() != null ? Visibility.Visible : Visibility.Collapsed;

        Loaded += (_, _) => RootScroll.ScrollToTop();
    }

    private void OnOpenConfigFolder(object sender, RoutedEventArgs e) => OpenFolder(AppSettings.SettingsDirectory);

    private void OnOpenSandboxieFolder(object sender, RoutedEventArgs e)
    {
        string dir = Path.GetDirectoryName(_settings.SbieStartExe.Trim().Trim('"')) ?? string.Empty;

        if (!Directory.Exists(dir))
            dir = Path.GetDirectoryName(SandboxieService.IniPath) ?? string.Empty;

        if (!Directory.Exists(dir))
            dir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        if (Directory.Exists(dir)) OpenFolder(dir);
    }

    private void OnOpenReadme(object sender, RoutedEventArgs e)
    {
        string? readme = AppInfo.FindReadme();
        if (readme == null) return;

        try
        {
            Process.Start(new ProcessStartInfo(readme) { UseShellExecute = true });
        }
        catch
        {
            // no associated app for .md
            OpenFolder(Path.GetDirectoryName(readme) ?? AppSettings.SettingsDirectory);
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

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
}
