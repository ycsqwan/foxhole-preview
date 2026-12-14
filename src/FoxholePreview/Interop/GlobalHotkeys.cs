using System.Runtime.InteropServices;
using FoxholePreview.Model;

namespace FoxholePreview.Interop;

public sealed record HotkeyBinding(int Id, uint Modifiers, uint Key, string Label, string Description)
{
    public string Gesture => HotkeyParser.Describe(Modifiers, Key);
}

public static class HotkeyCatalog
{
    public const int IdSlotFirst = 100;   // 100..109 => slot index 0..9
    public const int IdPrev = 111;
    public const int IdNext = 112;
    public const int IdToggleZoom = 120;
    public const int IdTogglePanel = 121;
    public const int IdTile = 122;
    public const int IdMinimizeAll = 123;

    public const uint DefaultModifiers = 0x0002 | 0x0001 | 0x4000; // MOD_CONTROL | MOD_ALT | MOD_NOREPEAT

    // Foxhole binds digits (weapons/emotes) and Ctrl+1..4 (vehicle seats), so slot hotkeys
    // use function keys that the game does not bind at all: F2-F7 and F9-F12.
    private static readonly uint[] SlotKeys =
    {
        0x71, 0x72, 0x73, 0x74, 0x75, 0x76, // F2-F7
        0x78, 0x79, 0x7A, 0x7B,             // F9-F12
    };

    /// <summary>Ctrl+Alt+F2..F7 / F9..F12 for the first ten slots.</summary>
    public static (uint Modifiers, uint Key) DefaultSlotGesture(int index)
    {
        uint key = SlotKeys[Math.Clamp(index, 0, SlotKeys.Length - 1)];
        return (DefaultModifiers, key);
    }

    public static List<HotkeyBinding> Build(AppSettings settings, bool includeWhenDisabled = false)
    {
        var list = new List<HotkeyBinding>();

        if (!settings.HotkeysEnabled && !includeWhenDisabled) return list;

        for (int i = 0; i < 10; i++)
        {
            var slot = i < settings.Slots.Count ? settings.Slots[i] : null;

            uint mods;
            uint key;
            if (slot != null && HotkeyParser.TryParse(slot.Hotkey, out uint customMods, out uint customKey))
            {
                mods = customMods;
                key = customKey;
            }
            else
            {
                (mods, key) = DefaultSlotGesture(i);
            }

            string name = slot?.Name ?? $"第 {i + 1} 个客户端";
            string description = slot != null
                ? $"切换到 {name}（第 {i + 1} 个槽位）"
                : $"切换到这个顺序上的客户端（没有对应槽位时按顺序匹配，例如宿主机客户端）";
            list.Add(new HotkeyBinding(IdSlotFirst + i, mods, key, $"聚焦 {name}", description));
        }

        if (!settings.HotkeysEnabled && !includeWhenDisabled) return list;

        // Base keys chosen to have no Foxhole default bind, so even games that read raw
        // keyboard state will not trigger a gameplay action while switching clients.
        list.Add(new HotkeyBinding(IdPrev, DefaultModifiers, 0x24, "上一个客户端", "循环切换到上一个已发现的客户端（Ctrl+Alt+Home）"));
        list.Add(new HotkeyBinding(IdNext, DefaultModifiers, 0x23, "下一个客户端", "循环切换到下一个已发现的客户端（Ctrl+Alt+End）"));
        list.Add(new HotkeyBinding(IdToggleZoom, DefaultModifiers, 0x2D, "预览开关", "显示或隐藏所有浮动预览窗（Ctrl+Alt+Insert）"));
        list.Add(new HotkeyBinding(IdTogglePanel, DefaultModifiers, 0xDC, "显示/隐藏面板", "隐藏管理面板，游戏不受影响（Ctrl+Alt+\\）"));
        list.Add(new HotkeyBinding(IdTile, DefaultModifiers, 0x4B, "平铺窗口", "把所有客户端按网格排列在主显示器（Ctrl+Alt+K）"));
        list.Add(new HotkeyBinding(IdMinimizeAll, DefaultModifiers, 0xBD, "最小化全部", "最小化所有客户端窗口（Ctrl+Alt+-）"));

        return list;
    }
}

/// <summary>Owns a message-only window and registers the global hotkeys on it.</summary>
public sealed class GlobalHotkeys : IDisposable
{
    private const string WindowClassName = "FoxholePreview.HotkeyWindow";
    private static readonly NativeMethods.WndProcHandler StaticProc = WndProc;
    private static GlobalHotkeys? Current;
    private static bool _classRegistered;

    private IntPtr _hwnd;
    private readonly HashSet<int> _registered = new();

    public event Action<int>? Pressed;
    public event Action<HotkeyBinding>? RegisterFailed;

    public void Install()
    {
        if (_hwnd != IntPtr.Zero) return;

        lock (typeof(GlobalHotkeys))
        {
            if (!_classRegistered)
            {
                var wc = new NativeMethods.WNDCLASSEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticProc),
                    hInstance = NativeMethods.GetModuleHandle(null),
                    lpszClassName = WindowClassName,
                };
                NativeMethods.RegisterClassEx(ref wc);
                _classRegistered = true;
            }
        }

        _hwnd = NativeMethods.CreateWindowEx(0, WindowClassName, string.Empty, 0, 0, 0, 0, 0,
            (IntPtr)(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); // HWND_MESSAGE

        Current = this;
    }

    public void Apply(IReadOnlyList<HotkeyBinding> bindings)
    {
        UnregisterAll();
        if (_hwnd == IntPtr.Zero) return;

        foreach (var binding in bindings)
        {
            if (!NativeMethods.RegisterHotKey(_hwnd, binding.Id, binding.Modifiers, binding.Key))
                RegisterFailed?.Invoke(binding);
            else
                _registered.Add(binding.Id);
        }
    }

    private void UnregisterAll()
    {
        foreach (int id in _registered)
            NativeMethods.UnregisterHotKey(_hwnd, id);
        _registered.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (ReferenceEquals(Current, this)) Current = null;
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = (int)wParam;
            Current?.Pressed?.Invoke(id);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hwnd, msg, wParam, lParam);
    }
}

