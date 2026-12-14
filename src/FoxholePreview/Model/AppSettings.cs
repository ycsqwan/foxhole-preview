using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FoxholePreview.Interop;

namespace FoxholePreview.Model;

public sealed class SlotConfig : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N")[..8];
    private string _name = "客户端";
    private string _box = string.Empty;
    private string _color = "#4CC2FF";
    private bool _enabled = true;
    private string _hotkey = string.Empty;
    private bool _priority;

    public string Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    public string Box
    {
        get => _box;
        set { _box = value; OnPropertyChanged(); }
    }

    public string Color
    {
        get => _color;
        set { _color = value; OnPropertyChanged(); }
    }

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; OnPropertyChanged(); }
    }

    /// <summary>Custom global hotkey gesture, e.g. "Ctrl+Alt+3". Empty = default by slot order.</summary>
    public string Hotkey
    {
        get => _hotkey;
        set { _hotkey = value ?? string.Empty; OnPropertyChanged(); }
    }

    /// <summary>Priority clients are never auto-minimized when another client takes focus.</summary>
    public bool Priority
    {
        get => _priority;
        set { _priority = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public SlotConfig Clone() => new()
    {
        Id = Id,
        Name = Name,
        Box = Box,
        Color = Color,
        Enabled = Enabled,
        Hotkey = Hotkey,
        Priority = Priority,
    };
}

public sealed class WindowRect
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class AppSettings
{
    // floating preview windows
    public double PreviewWidth { get; set; } = 320;
    public double PreviewHeight { get; set; } = 180;
    public double PreviewOpacity { get; set; } = 0.55;
    public bool PreviewTopmost { get; set; } = true;
    public bool PreviewZoom { get; set; } = true;
    public double PreviewZoomFactor { get; set; } = 2.0;
    /// <summary>Zoom anchor: NW, N, NE, W, C, E, SW, S, SE.</summary>
    public string PreviewZoomAnchor { get; set; } = "NW";
    public int PreviewRefreshMs { get; set; } = 500;
    public bool MinimizeInactiveClients { get; set; }
    public bool PreviewLabels { get; set; } = true;
    public bool PreviewSnap { get; set; } = true;
    public bool PreviewKeepAspect { get; set; } = true;
    /// <summary>"auto" = use PrintWindow when DWM registration fails, "force" = always capture, "off" = DWM only.</summary>
    public string CaptureMode { get; set; } = "auto";
    public bool HideActivePreview { get; set; }
    public bool HidePreviewOnLostFocus { get; set; }
    public bool PreviewsVisible { get; set; } = true;
    public Dictionary<string, WindowRect> PreviewLayout { get; set; } = new();
    public List<string> HiddenPreviews { get; set; } = new();

    // detection
    public List<string> ProcessNames { get; set; } = AppInfo.DefaultProcessNames.ToList();
    public bool HotkeysEnabled { get; set; } = true;

    // sandboxie / launch
    public string SbieStartExe { get; set; } = string.Empty;
    public string SteamExe { get; set; } = string.Empty;
    public string GameExe { get; set; } = string.Empty;
    public string SteamAppId { get; set; } = AppInfo.DefaultSteamAppId;
    public string LaunchArguments { get; set; } = "/box:{box} /silent \"{steam}\" -applaunch {appid}";

    // management panel
    public List<SlotConfig> Slots { get; set; } = new();
    public Dictionary<string, WindowRect> SavedLayout { get; set; } = new();
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1020;
    public double WindowHeight { get; set; } = 660;
    public bool WindowMaximized { get; set; }
    public bool SandboxPanelVisible { get; set; } = true;
    public bool PanelTopmost { get; set; } = true;

    [JsonIgnore]
    public string SettingsPath { get; private set; } = string.Empty;

    public static string SettingsDirectory
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FoxholePreview");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string DefaultSettingsPath
    {
        get
        {
            string portable = Path.Combine(AppContext.BaseDirectory, "settings.json");
            if (File.Exists(portable)) return portable;
            return Path.Combine(SettingsDirectory, "settings.json");
        }
    }

    public static AppSettings Load()
    {
        string path = DefaultSettingsPath;
        bool migrated = false;

        // Pick up settings from the old "Foxhole O Viewer" folder on first run.
        if (!File.Exists(path))
        {
            string legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FoxholeOViewer",
                "settings.json");

            if (File.Exists(legacy))
            {
                path = legacy;
                migrated = true;
            }
        }

        AppSettings settings;

        try
        {
            settings = File.Exists(path)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings()
                : new AppSettings();
        }
        catch
        {
            settings = new AppSettings();
        }

        settings.SettingsPath = migrated ? DefaultSettingsPath : path;
        settings.ApplyDetectedDefaults();

        if (migrated) settings.Save();

        return settings;
    }

    private void ApplyDetectedDefaults()
    {
        if (string.IsNullOrWhiteSpace(SbieStartExe) || !File.Exists(SbieStartExe))
            SbieStartExe = SandboxieService.DetectStartExe();

        if (string.IsNullOrWhiteSpace(SteamExe) || !File.Exists(SteamExe))
            SteamExe = SandboxieService.DetectSteamExe();

        if (string.IsNullOrWhiteSpace(GameExe) || !File.Exists(GameExe))
            GameExe = SandboxieService.DetectGameExe();

        ProcessNames ??= AppInfo.DefaultProcessNames.ToList();
        Slots ??= new List<SlotConfig>();
        SavedLayout ??= new Dictionary<string, WindowRect>();
        PreviewLayout ??= new Dictionary<string, WindowRect>();
        HiddenPreviews ??= new List<string>();

        // Configs written before we knew about the real UE shipping executable only watch "War".
        if (!ProcessNames.Any(p => p.Contains('*') || p.Contains('?')) &&
            !ProcessNames.Any(p => p.Equals("War-Win64-Shipping", StringComparison.OrdinalIgnoreCase)))
        {
            ProcessNames.Add("War-Win64-Shipping");
        }

        if (Slots.Count == 0)
            ImportBoxes();

        if (string.IsNullOrWhiteSpace(LaunchArguments))
            LaunchArguments = "/box:{box} /silent \"{steam}\" -applaunch {appid}";
    }

    /// <summary>Replaces the slot list with the enabled Sandboxie boxes (keeps existing names/colours by box).</summary>
    public void ImportBoxes()
    {
        var existing = new Dictionary<string, SlotConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in Slots)
        {
            if (!string.IsNullOrWhiteSpace(slot.Box) && !existing.ContainsKey(slot.Box))
                existing[slot.Box] = slot;
        }

        var boxes = SandboxieService.GetBoxNames(forceReload: true);
        if (boxes.Count == 0) return;

        // DefaultBox is Sandboxie's catch-all sandbox; not a game client by default.
        var candidates = boxes.Where(b => !b.Equals("DefaultBox", StringComparison.OrdinalIgnoreCase)).ToList();
        if (candidates.Count == 0) candidates = boxes.ToList();

        Slots.Clear();
        int i = 0;
        foreach (var box in candidates)
        {
            i++;
            if (existing.TryGetValue(box, out var old))
            {
                Slots.Add(old);
                continue;
            }

            Slots.Add(new SlotConfig
            {
                Name = $"客户端 {i}",
                Box = box,
                Color = Palette(i),
            });
        }

        // keep manually added slots that are not tied to a box
        foreach (var slot in existing.Values.Where(s => string.IsNullOrWhiteSpace(s.Box)))
            Slots.Add(slot);
    }

    public static string Palette(int index)
    {
        string[] colors =
        {
            "#4CC2FF", "#F2A65A", "#7BD88F", "#D18CF0", "#F0D46B",
            "#F07C7C", "#6FE3D4", "#A8B6FF", "#E08FB6", "#9BBF72",
        };
        return colors[(index - 1) % colors.Length];
    }

    public void Save()
    {
        try
        {
            string path = string.IsNullOrEmpty(SettingsPath) ? DefaultSettingsPath : SettingsPath;
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // ignore
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

