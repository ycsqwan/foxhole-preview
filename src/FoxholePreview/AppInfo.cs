using System.IO;
using System.Reflection;

namespace FoxholePreview;

/// <summary>Single place for product name, version and default process names.</summary>
public static class AppInfo
{
    public const string Name = "Foxhole Preview";
    public const string Tagline = "Foxhole 多开窗口管理器 —— 停靠、预览、切换，一个面板管好所有客户端。";
    public const string DefaultSteamAppId = "505460";

    /// <summary>Foxhole's real game executable is War-Win64-Shipping.exe; War.exe is only the launcher shell.</summary>
    public static readonly string[] DefaultProcessNames = { "War", "War-Win64-Shipping", "Foxhole" };

    public static string Version
    {
        get
        {
            var assembly = typeof(AppInfo).Assembly;
            string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }

            var v = assembly.GetName().Version;
            return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>README shipped next to the exe, or in a parent folder during development.</summary>
    public static string? FindReadme()
    {
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "README.md");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }
}
