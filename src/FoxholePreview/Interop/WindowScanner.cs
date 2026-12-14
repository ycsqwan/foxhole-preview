using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace FoxholePreview.Interop;

public sealed record GameWindow(
    IntPtr Hwnd,
    int ProcessId,
    string Title,
    string ProcessName,
    bool IsMinimized,
    bool IsForeground,
    bool IsSandboxed,
    bool IsFullscreen)
{
    public string ShortTitle => Title.Replace("[#]", string.Empty).Trim();
}

public static class WindowScanner
{
    private static readonly Dictionary<int, string> ProcessNameCache = new();
    private static readonly object CacheLock = new();

    public static List<GameWindow> FindGameWindows(IEnumerable<string> processNames, int excludePid)
    {
        var patterns = processNames
            .Select(NormalizeName)
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (patterns.Count == 0) return new List<GameWindow>();

        var fg = NativeMethods.GetForegroundWindow();
        var result = new List<GameWindow>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;
            if (NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero) return true;

            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;

            if (NativeMethods.GetWindowTextLength(hwnd) <= 0) return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || (int)pid == excludePid) return true;

            string procName = GetProcessName((int)pid);
            if (procName.Length == 0 || !ProcessNameMatches(procName, patterns)) return true;

            string title = NativeMethods.GetWindowTitle(hwnd);
            result.Add(new GameWindow(
                hwnd,
                (int)pid,
                title,
                procName,
                NativeMethods.IsIconic(hwnd),
                hwnd == fg,
                title.Contains("[#]"),
                IsFullscreenWindow(hwnd)));

            return true;
        }, IntPtr.Zero);

        return result;
    }

    /// <summary>
    /// Exclusive fullscreen (or borderless fullscreen): the window covers its monitor and
    /// either has no caption or is a popup. Windows cannot composite previews over it.
    /// </summary>
    private static bool IsFullscreenWindow(IntPtr hwnd)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return false;

        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return false;

        var info = new NativeMethods.MONITORINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>(),
        };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return false;

        var mon = info.rcMonitor;
        bool coversMonitor = rect.Left <= mon.Left + 2 && rect.Top <= mon.Top + 2 &&
                             rect.Right >= mon.Right - 2 && rect.Bottom >= mon.Bottom - 2;
        if (!coversMonitor) return false;

        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
        bool popup = (style & 0x80000000L) != 0;
        bool noCaption = (style & NativeMethods.WS_CAPTION) == 0;

        return popup || noCaption;
    }

    /// <summary>Exact name, or a glob ("War*", "*-Shipping") when the entry contains * or ?.</summary>
    private static bool ProcessNameMatches(string name, List<string> patterns)
    {
        foreach (var pattern in patterns)
        {
            if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0)
            {
                if (string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase)) return true;
                continue;
            }

            string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            if (Regex.IsMatch(name, regex, RegexOptions.IgnoreCase)) return true;
        }

        return false;
    }

    public static string GetProcessName(int pid)
    {
        lock (CacheLock)
        {
            if (ProcessNameCache.TryGetValue(pid, out var cached)) return cached;
        }

        string name = string.Empty;
        try
        {
            using var p = Process.GetProcessById(pid);
            name = p.ProcessName;
        }
        catch
        {
            // process vanished
        }

        lock (CacheLock)
        {
            if (name.Length > 0) ProcessNameCache[pid] = name;
        }

        return name;
    }

    public static void ForgetProcess(int pid)
    {
        lock (CacheLock) ProcessNameCache.Remove(pid);
    }

    private static string NormalizeName(string raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s;
    }

    public static string DescribeWindow(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        sb.Append(NativeMethods.GetWindowClass(hwnd));
        sb.Append(" | ");
        sb.Append(NativeMethods.GetWindowTitle(hwnd));
        return sb.ToString();
    }
}

