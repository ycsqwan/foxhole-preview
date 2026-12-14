using System.Collections.ObjectModel;
using System.Windows.Threading;
using FoxholePreview.Interop;
using FoxholePreview.Model;

namespace FoxholePreview.Services;

public sealed class ClientManager : IDisposable
{
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<IntPtr, ClientTile> _live = new();
    private readonly Queue<string> _pendingBoxes = new();

    private Dictionary<int, string> _pidToBox = new();
    private Dictionary<string, int> _boxCounts = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _scanStamp = DateTime.MinValue;
    private int _scanRunning;
    private bool _disposed;
    private ClientTile? _lastForegroundTile;

    public ObservableCollection<ClientTile> Tiles { get; } = new();
    public ObservableCollection<SandboxStatus> Boxes { get; } = new();

    public event Action<string>? Log;
    public event Action? Changed;

    public AppSettings Settings => _settings;

    public ClientTile? ForegroundTile => Tiles.FirstOrDefault(t => t.IsForeground);

    public ClientManager(AppSettings settings)
    {
        _settings = settings;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(750),
        };
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start()
    {
        RebuildBoxList();
        Refresh();
        _timer.Start();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
    }

    // ------------------------------------------------------------ discovery

    public void Refresh()
    {
        if (_disposed) return;

        KickScan();

        var windows = WindowScanner.FindGameWindows(_settings.ProcessNames, Environment.ProcessId);
        var seen = new HashSet<IntPtr>();

        foreach (var window in windows)
        {
            seen.Add(window.Hwnd);

            if (!_live.TryGetValue(window.Hwnd, out var tile))
            {
                tile = new ClientTile();
                tile.Update(window);
                AssignSlot(tile);
                _live[window.Hwnd] = tile;
                Tiles.Add(tile);
            }
            else
            {
                tile.Update(window);
            }

            ReconcileSlot(tile);
            tile.IsHost = tile.Slot == null;
        }

        foreach (var entry in _live.ToList())
        {
            if (seen.Contains(entry.Key) && NativeMethods.IsWindow(entry.Key)) continue;
            _live.Remove(entry.Key);
            Tiles.Remove(entry.Value);
        }

        ApplyBoxCounts();
        SortTiles();
        MinimizePreviousClient();
        Changed?.Invoke();
    }

    private void AssignSlot(ClientTile tile)
    {
        while (_pendingBoxes.Count > 0)
        {
            string box = _pendingBoxes.Dequeue();
            var pending = _settings.Slots.FirstOrDefault(s => string.Equals(s.Box, box, StringComparison.OrdinalIgnoreCase));
            if (pending != null && !IsSlotTaken(pending, tile))
            {
                tile.SetSlot(pending);
                return;
            }
        }

        if (_pidToBox.TryGetValue(tile.ProcessId, out string? boxName))
        {
            var slot = _settings.Slots.FirstOrDefault(s =>
                s.Enabled && string.Equals(s.Box, boxName, StringComparison.OrdinalIgnoreCase) && !IsSlotTaken(s, tile));
            slot ??= _settings.Slots.FirstOrDefault(s =>
                string.Equals(s.Box, boxName, StringComparison.OrdinalIgnoreCase));
            if (slot != null)
            {
                tile.SetSlot(slot);
                return;
            }
        }

        var free = _settings.Slots.FirstOrDefault(s => s.Enabled && !IsSlotTaken(s, tile));
        if (free == null) return;

        // Only fall back to "first free slot" when Sandboxie cannot tell us anything
        // (no Start.exe, no boxes). Otherwise a host process would steal a sandbox slot.
        bool sandboxScanAvailable = _scanStamp != DateTime.MinValue && _settings.Slots.Any(s => !string.IsNullOrWhiteSpace(s.Box));
        if (sandboxScanAvailable) return;

        tile.SetSlot(free);
    }

    private bool IsSlotTaken(SlotConfig slot, ClientTile except) =>
        Tiles.Any(t => !ReferenceEquals(t, except) && ReferenceEquals(t.Slot, slot));

    /// <summary>
    /// The pid→sandbox map arrives asynchronously, so a tile may start on a fallback slot.
    /// Once the real sandbox is known, move it to the matching slot (unless the user bound it manually).
    /// </summary>
    private void ReconcileSlot(ClientTile tile)
    {
        if (tile.ManuallyBound) return;
        if (!_pidToBox.TryGetValue(tile.ProcessId, out string? box)) return;
        if (tile.Slot != null && string.Equals(tile.Slot.Box, box, StringComparison.OrdinalIgnoreCase)) return;

        var target = _settings.Slots.FirstOrDefault(s =>
            s.Enabled && string.Equals(s.Box, box, StringComparison.OrdinalIgnoreCase) && !IsSlotTaken(s, tile));
        if (target == null) return;

        tile.SetSlot(target);
        tile.RefreshVisuals();
    }

    private void SortTiles()
    {
        var order = new Dictionary<SlotConfig, int>();
        for (int i = 0; i < _settings.Slots.Count; i++) order[_settings.Slots[i]] = i;

        var sorted = Tiles
            .OrderBy(t => t.Slot != null && order.TryGetValue(t.Slot, out int idx) ? idx : 900)
            .ThenBy(t => t.Slot == null ? (long)t.Hwnd : 0)
            .ThenBy(t => (long)t.Hwnd)
            .ToList();

        for (int target = 0; target < sorted.Count; target++)
        {
            int current = Tiles.IndexOf(sorted[target]);
            if (current != target) Tiles.Move(current, target);
        }

        for (int i = 0; i < Tiles.Count; i++) Tiles[i].Ordinal = i + 1;

        foreach (var tile in Tiles)
        {
            int index = tile.Slot != null ? _settings.Slots.IndexOf(tile.Slot) : -1;

            if (index >= 0 && index < 10)
            {
                if (!string.IsNullOrWhiteSpace(tile.Slot!.Hotkey) &&
                    HotkeyParser.TryParse(tile.Slot.Hotkey, out uint mods, out uint key))
                {
                    tile.HotkeyText = HotkeyParser.Describe(mods, key);
                }
                else
                {
                    var (defaultMods, defaultKey) = HotkeyCatalog.DefaultSlotGesture(index);
                    tile.HotkeyText = HotkeyParser.Describe(defaultMods, defaultKey);
                }
            }
            else
            {
                // Host / unbound clients are still reachable through the ordinal hotkey.
                int ordinalIndex = tile.Ordinal - 1;
                if (ordinalIndex >= 0 && ordinalIndex < 10)
                {
                    var (defaultMods, defaultKey) = HotkeyCatalog.DefaultSlotGesture(ordinalIndex);
                    tile.HotkeyText = HotkeyParser.Describe(defaultMods, defaultKey);
                }
                else
                {
                    tile.HotkeyText = string.Empty;
                }
            }
        }
    }

    /// <summary>Optional EVE-O style behaviour: when another client takes focus, minimize the previous one.</summary>
    private void MinimizePreviousClient()
    {
        var foreground = Tiles.FirstOrDefault(t => t.IsForeground);
        if (foreground == null) return;
        if (ReferenceEquals(foreground, _lastForegroundTile)) return;

        var previous = _lastForegroundTile;
        _lastForegroundTile = foreground;

        if (!_settings.MinimizeInactiveClients || previous == null) return;
        if (previous.Slot?.Priority == true) return;
        if (previous.Hwnd == IntPtr.Zero || !NativeMethods.IsWindow(previous.Hwnd)) return;
        if (NativeMethods.IsIconic(previous.Hwnd)) return;

        WindowActions.Minimize(previous.Hwnd);
    }

    // ------------------------------------------------------------ sandbox scan

    private void KickScan()
    {
        if (string.IsNullOrWhiteSpace(_settings.SbieStartExe)) return;
        if ((DateTime.UtcNow - _scanStamp).TotalMilliseconds < 2200) return;
        if (Interlocked.CompareExchange(ref _scanRunning, 1, 0) != 0) return;

        string start = _settings.SbieStartExe;
        Task.Run(() => SandboxieService.ScanBoxes(start))
            .ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion)
                {
                    _pidToBox = t.Result.PidToBox;
                    _boxCounts = t.Result.ProcessCounts;
                    _scanStamp = DateTime.UtcNow;
                }
                Interlocked.Exchange(ref _scanRunning, 0);
            }, TaskScheduler.Default);
    }

    private void ApplyBoxCounts()
    {
        foreach (var box in Boxes)
            box.ProcessCount = _boxCounts.TryGetValue(box.Name, out int count) ? count : 0;
    }

    public void RebuildBoxList()
    {
        _scanStamp = DateTime.MinValue;
        var infos = SandboxieService.GetBoxes(forceReload: true);

        var names = new List<string>();
        foreach (var info in infos.Where(i => i.Enabled)) names.Add(info.Name);

        foreach (var slot in _settings.Slots)
        {
            if (string.IsNullOrWhiteSpace(slot.Box)) continue;
            if (!names.Contains(slot.Box, StringComparer.OrdinalIgnoreCase)) names.Add(slot.Box);
        }

        Boxes.Clear();
        foreach (var name in names)
        {
            string? color = infos.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))?.BorderColor;
            Boxes.Add(new SandboxStatus(name, color, true));
        }
    }

    // ------------------------------------------------------------ actions

    public void FocusTile(ClientTile? tile)
    {
        if (tile == null || tile.Hwnd == IntPtr.Zero) return;
        WindowActions.Focus(tile.Hwnd);
    }

    public void FocusOrdinal(int ordinal)
    {
        var tile = Tiles.FirstOrDefault(t => t.Ordinal == ordinal);
        FocusTile(tile);
    }

    public void FocusSlotIndex(int index)
    {
        if (index >= 0 && index < _settings.Slots.Count)
        {
            var slot = _settings.Slots[index];
            var tile = Tiles.FirstOrDefault(t => ReferenceEquals(t.Slot, slot));
            if (tile != null)
            {
                FocusTile(tile);
                return;
            }
        }

        // No bound client for that slot: fall back to the ordinal (host / unbound clients).
        FocusOrdinal(index + 1);
    }

    public void Cycle(int delta)
    {
        if (Tiles.Count == 0) return;
        int index = Tiles.IndexOf(ForegroundTile ?? Tiles[0]);
        if (index < 0) index = 0;
        int next = (index + delta + Tiles.Count) % Tiles.Count;
        FocusTile(Tiles[next]);
    }

    public void MinimizeAll()
    {
        foreach (var tile in Tiles)
            WindowActions.Minimize(tile.Hwnd);
    }

    public void TileWindows()
    {
        var targets = Tiles.Where(t => t.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(t.Hwnd)).ToList();
        if (targets.Count == 0) return;

        var work = GetPrimaryWorkArea();
        int n = targets.Count;
        int cols = n <= 1 ? 1 : n <= 2 ? 2 : n <= 4 ? 2 : n <= 6 ? 3 : n <= 9 ? 3 : 4;
        int rows = (int)Math.Ceiling(n / (double)cols);
        int w = work.Width / cols;
        int h = work.Height / rows;

        for (int i = 0; i < n; i++)
        {
            int x = work.Left + (i % cols) * w;
            int y = work.Top + (i / cols) * h;
            WindowActions.MoveResize(targets[i].Hwnd, x, y, w, h);
        }
    }

    public void SaveLayout()
    {
        _settings.SavedLayout.Clear();
        foreach (var tile in Tiles)
        {
            if (tile.Slot == null) continue;
            if (!WindowActions.TryGetRect(tile.Hwnd, out var rect)) continue;

            _settings.SavedLayout[tile.Slot.Id] = new WindowRect
            {
                Left = rect.Left,
                Top = rect.Top,
                Width = rect.Width,
                Height = rect.Height,
            };
        }

        _settings.Save();
    }

    public void RestoreLayout()
    {
        foreach (var tile in Tiles)
        {
            if (tile.Slot == null) continue;
            if (!_settings.SavedLayout.TryGetValue(tile.Slot.Id, out var rect)) continue;
            WindowActions.MoveResize(tile.Hwnd, rect.Left, rect.Top, rect.Width, rect.Height);
        }
    }

    public void LaunchSlot(SlotConfig slot)
    {
        if (string.IsNullOrWhiteSpace(slot.Box))
        {
            Log?.Invoke("这个槽位没有关联沙盘，请先在设置里填写沙盘名。");
            return;
        }

        _pendingBoxes.Enqueue(slot.Box);
        Log?.Invoke($"正在沙盘 {slot.Box} 中启动 Foxhole…");

        var result = SandboxieService.Launch(
            _settings.SbieStartExe,
            _settings.LaunchArguments,
            slot.Box,
            _settings.SteamExe,
            _settings.GameExe,
            _settings.SteamAppId,
            message => Log?.Invoke(message));

        var status = Boxes.FirstOrDefault(b => string.Equals(b.Name, slot.Box, StringComparison.OrdinalIgnoreCase));
        if (status != null) status.LastAction = result.Ok ? "启动请求已发送" : "启动失败";

        Log?.Invoke(result.Message);
        OnLaunchRequested();
    }

    public void LaunchAll()
    {
        foreach (var slot in _settings.Slots.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Box)))
        {
            LaunchSlot(slot);
            Thread.Sleep(120);
        }
    }

    public void TerminateBox(string box)
    {
        var status = Boxes.FirstOrDefault(b => string.Equals(b.Name, box, StringComparison.OrdinalIgnoreCase));
        if (status != null) status.Busy = true;

        var result = SandboxieService.Terminate(_settings.SbieStartExe, box);

        if (status != null)
        {
            status.Busy = false;
            status.LastAction = result.Ok ? "已结束" : "结束失败";
        }

        Log?.Invoke(result.Message);
        _scanStamp = DateTime.MinValue;
        Refresh();
    }

    private void OnLaunchRequested()
    {
        _scanStamp = DateTime.MinValue;
        // Give the sandbox a moment to spawn the game before the next scan.
        _ = Task.Delay(1500).ContinueWith(_ =>
        {
            if (_disposed) return;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(Refresh));
        });
    }

    public void BindTile(ClientTile tile, SlotConfig? slot)
    {
        tile.ManuallyBound = true;
        tile.SetSlot(slot);
        tile.RefreshVisuals();
        SortTiles();
    }

    /// <summary>Re-applies slot assignments after the slot list was edited in settings.</summary>
    public void RebindAll()
    {
        foreach (var tile in Tiles)
        {
            tile.ManuallyBound = false;
            tile.SetSlot(null);
        }
        foreach (var tile in Tiles) AssignSlot(tile);
        foreach (var tile in Tiles) tile.RefreshVisuals();
        SortTiles();
    }

    private static NativeMethods.RECT GetPrimaryWorkArea()
    {
        var monitor = NativeMethods.MonitorFromWindow(IntPtr.Zero, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return new NativeMethods.RECT
            {
                Left = 0,
                Top = 0,
                Right = (int)System.Windows.SystemParameters.PrimaryScreenWidth,
                Bottom = (int)System.Windows.SystemParameters.PrimaryScreenHeight,
            };

        return info.rcWork;
    }
}

