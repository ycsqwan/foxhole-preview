using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FoxholePreview.Interop;

public sealed record SandboxInfo(string Name, bool Enabled, string? BorderColor);

/// <summary>
/// Thin wrapper around Sandboxie's command line tools (Start.exe / Sandboxie.ini).
/// Everything here is read-only except Launch() and Terminate().
/// </summary>
public static class SandboxieService
{
    private static readonly object CacheLock = new();
    private static List<SandboxInfo>? _boxes;
    private static DateTime _boxesStamp = DateTime.MinValue;
    private static readonly Dictionary<string, (HashSet<int> Pids, DateTime Stamp)> PidCache = new(StringComparer.OrdinalIgnoreCase);

    private static string? _iniPath;

    /// <summary>Sandboxie.ini resolved from the Windows folder, Start.exe's folder or ProgramData.</summary>
    public static string IniPath => _iniPath ??= ResolveIniPath();

    private static string ResolveIniPath()
    {
        var candidates = new List<string>();

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows.Length > 0) candidates.Add(Path.Combine(windows, "Sandboxie.ini"));

        string start = DetectStartExe();
        if (start.Length > 0)
        {
            string? dir = Path.GetDirectoryName(start);
            if (!string.IsNullOrEmpty(dir)) candidates.Add(Path.Combine(dir, "Sandboxie.ini"));
        }

        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (programData.Length > 0) candidates.Add(Path.Combine(programData, "Sandboxie", "Sandboxie.ini"));

        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // ignore malformed paths
            }
        }

        return string.Empty;
    }

    /// <summary>Root paths ("C:", "D:", ...) of ready fixed drives; no drive letters are hardcoded.</summary>
    private static IEnumerable<string> FixedDriveRoots()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            yield break;
        }

        foreach (var drive in drives)
        {
            bool usable;
            try
            {
                usable = drive.DriveType == DriveType.Fixed && drive.IsReady;
            }
            catch
            {
                usable = false;
            }

            if (usable) yield return drive.RootDirectory.FullName.TrimEnd('\\');
        }
    }

    // ---------------- sandbox list ----------------

    public static List<SandboxInfo> GetBoxes(bool forceReload = false)
    {
        lock (CacheLock)
        {
            if (!forceReload && _boxes != null && (DateTime.UtcNow - _boxesStamp).TotalSeconds < 10)
                return _boxes;
        }

        var list = new List<SandboxInfo>();
        string ini = IniPath;
        if (ini.Length == 0) return list;

        try
        {
            string current = string.Empty;
            bool enabled = true;
            string? border = null;

            void Flush()
            {
                if (current.Length == 0) return;
                if (current.StartsWith("GlobalSettings", StringComparison.OrdinalIgnoreCase)) return;
                if (current.StartsWith("UserSettings_", StringComparison.OrdinalIgnoreCase)) return;
                list.Add(new SandboxInfo(current, enabled, border));
            }

            foreach (var raw in File.ReadAllLines(ini, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    Flush();
                    current = line[1..^1].Trim();
                    enabled = true;
                    border = null;
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0 || current.Length == 0) continue;

                string key = line[..eq].Trim();
                string value = line[(eq + 1)..].Trim();

                if (key.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
                    enabled = !value.Equals("n", StringComparison.OrdinalIgnoreCase) &&
                              !value.Equals("no", StringComparison.OrdinalIgnoreCase) &&
                              value != "0";
                else if (key.Equals("BorderColor", StringComparison.OrdinalIgnoreCase))
                    border = value;
            }

            Flush();
        }
        catch
        {
            // ignore malformed ini
        }

        lock (CacheLock)
        {
            _boxes = list;
            _boxesStamp = DateTime.UtcNow;
        }

        return list;
    }

    public static IReadOnlyList<string> GetBoxNames(bool forceReload = false) =>
        GetBoxes(forceReload).Where(b => b.Enabled).Select(b => b.Name).ToList();

    // ---------------- per-box process list ----------------

    public static HashSet<int> ListProcessIds(string startExe, string box, bool forceRefresh = false)
    {
        if (string.IsNullOrWhiteSpace(startExe) || !File.Exists(startExe)) return new HashSet<int>();

        lock (CacheLock)
        {
            if (!forceRefresh && PidCache.TryGetValue(box, out var entry) &&
                (DateTime.UtcNow - entry.Stamp).TotalMilliseconds < 2500)
                return entry.Pids;
        }

        var pids = new HashSet<int>();
        try
        {
            var run = RunTool(startExe, $"/box:{box} /listpids", 4000);
            foreach (var token in run.Output.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(token, out int pid) && pid > 4)
                    pids.Add(pid);
            }
        }
        catch
        {
            // Sandboxie not available => empty list
        }

        lock (CacheLock)
        {
            PidCache[box] = (pids, DateTime.UtcNow);
        }

        return pids;
    }

    /// <summary>Maps every running pid inside any enabled box to its box name.</summary>
    public static Dictionary<int, string> GetPidToBoxMap(string startExe)
    {
        var map = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(startExe) || !File.Exists(startExe)) return map;

        foreach (var box in GetBoxNames())
        {
            foreach (int pid in ListProcessIds(startExe, box))
                if (!map.ContainsKey(pid))
                    map[pid] = box;
        }

        return map;
    }

    public sealed record BoxScan(Dictionary<int, string> PidToBox, Dictionary<string, int> ProcessCounts);

    /// <summary>One pass over every enabled box: pid -> box and per-box process counts.</summary>
    public static BoxScan ScanBoxes(string startExe)
    {
        var pidToBox = new Dictionary<int, string>();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(startExe) || !File.Exists(startExe)) return new BoxScan(pidToBox, counts);

        foreach (var box in GetBoxNames())
        {
            var pids = ListProcessIds(startExe, box);
            counts[box] = pids.Count;
            foreach (int pid in pids)
                if (!pidToBox.ContainsKey(pid))
                    pidToBox[pid] = box;
        }

        return new BoxScan(pidToBox, counts);
    }

    // ---------------- actions ----------------

    public static (bool Ok, string Message) Launch(string startExe, string argumentsTemplate, string box,
        string steamExe, string gameExe, string appId, Action<string>? log = null)
    {
        if (!File.Exists(startExe))
            return (false, "找不到 Sandboxie 的 Start.exe，请在设置里指定路径。");

        string args = argumentsTemplate
            .Replace("{box}", box)
            .Replace("{steam}", steamExe)
            .Replace("{game}", gameExe)
            .Replace("{appid}", appId);

        var psi = new ProcessStartInfo(startExe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(startExe) ?? Environment.CurrentDirectory,
        };

        try
        {
            using var p = Process.Start(psi);
            if (p == null) return (false, "Start.exe 启动失败。");
            string err = p.StandardError.ReadToEnd();
            p.WaitForExit(2500);
            log?.Invoke($"Start.exe /box:{box} 已执行 (exit={(p.HasExited ? p.ExitCode : -999)})");
            return (true, string.IsNullOrWhiteSpace(err) ? $"已请求在沙盘 {box} 中启动客户端" : err.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static (bool Ok, string Message) Terminate(string startExe, string box)
    {
        if (!File.Exists(startExe))
            return (false, "找不到 Start.exe。");

        try
        {
            var run = RunTool(startExe, $"/box:{box} /terminate", 5000);
            lock (CacheLock) PidCache.Remove(box);
            return (true, string.IsNullOrWhiteSpace(run.Output) ? $"已结束沙盘 {box} 内的进程" : run.Output.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static (int ExitCode, string Output) RunTool(string exe, string args, int timeoutMs)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var p = Process.Start(psi);
        if (p == null) return (-1, string.Empty);

        var sb = new StringBuilder();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();

        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(); } catch { }
            return (-2, string.Empty);
        }

        sb.Append(outTask.GetAwaiter().GetResult());
        sb.Append(errTask.GetAwaiter().GetResult());
        return (p.ExitCode, sb.ToString());
    }

    // ---------------- auto detection ----------------

    public static string DetectStartExe()
    {
        // 1) A running Sandboxie component tells us the install folder.
        foreach (var name in new[] { "SbieCtrl", "SbieSvc", "SandboxieCrypto" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        string? path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path))
                        {
                            string dir = Path.GetDirectoryName(path) ?? string.Empty;
                            string candidate = Path.Combine(dir, "Start.exe");
                            if (File.Exists(candidate)) return candidate;
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }

        // 2) Registry
        foreach (var keyPath in new[]
                 {
                     @"SOFTWARE\Sandboxie", @"SOFTWARE\WOW6432Node\Sandboxie",
                     @"SOFTWARE\Sandboxie-Plus", @"SOFTWARE\WOW6432Node\Sandboxie-Plus",
                 })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(keyPath);
                string? dir = key?.GetValue("InstallDir") as string ?? key?.GetValue("SbieHome") as string;
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    string candidate = Path.Combine(dir, "Start.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
        }

        // 3) Common install folders
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        foreach (var root in roots)
        {
            foreach (var sub in new[] { "Sandboxie-Plus", "Sandboxie" })
            {
                try
                {
                    string candidate = Path.Combine(root, sub, "Start.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }

        return string.Empty;
    }

    public static string DetectSteamExe()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            string? exe = key?.GetValue("SteamExe") as string;
            if (!string.IsNullOrWhiteSpace(exe))
            {
                exe = exe.Replace('/', '\\');
                if (File.Exists(exe)) return exe;
            }

            string? path = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(path))
            {
                string candidate = Path.Combine(path.Replace('/', '\\'), "steam.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch { }

        foreach (var root in FixedDriveRoots())
        {
            foreach (var folder in new[] { "steam", "Steam", @"Program Files (x86)\Steam", @"Program Files\Steam" })
            {
                try
                {
                    string candidate = Path.Combine(root, folder, "steam.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }

        return string.Empty;
    }

    public static string DetectGameExe()
    {
        string steam = DetectSteamExe();
        var libraries = new List<string>();

        if (steam.Length > 0)
        {
            string steamRoot = Path.GetDirectoryName(steam) ?? string.Empty;
            libraries.Add(steamRoot);

            string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            try
            {
                if (File.Exists(vdf))
                {
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string p = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (!libraries.Contains(p, StringComparer.OrdinalIgnoreCase)) libraries.Add(p);
                    }
                }
            }
            catch { }
        }

        foreach (var lib in libraries)
        {
            try
            {
                string candidate = Path.Combine(lib, "steamapps", "common", "Foxhole", "War.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }

        foreach (var root in FixedDriveRoots())
        {
            foreach (var prefix in new[] { "", "steam", "Steam", "SteamLibrary" })
            {
                try
                {
                    string baseDir = prefix.Length == 0 ? root : Path.Combine(root, prefix);
                    string candidate = Path.Combine(baseDir, "steamapps", "common", "Foxhole", "War.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }

        return string.Empty;
    }
}

