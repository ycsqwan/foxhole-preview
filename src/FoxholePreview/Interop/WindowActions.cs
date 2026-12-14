namespace FoxholePreview.Interop;

public static class WindowActions
{
    /// <summary>Restores (if minimised) and brings <paramref name="hwnd"/> to the foreground.</summary>
    public static bool Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;

        try
        {
            if (NativeMethods.IsIconic(hwnd))
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
            else
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNORMAL);

            if (NativeMethods.SetForegroundWindow(hwnd)) return true;

            // The foreground lock rejects background apps. Attach to the foreground thread
            // so the call is treated as if it came from the window that has focus.
            uint fgThread = 0;
            var fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero)
                fgThread = NativeMethods.GetWindowThreadProcessId(fg, out _);

            uint myThread = NativeMethods.GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != myThread &&
                            NativeMethods.AttachThreadInput(myThread, fgThread, true);

            bool ok;
            try
            {
                ok = NativeMethods.SetForegroundWindow(hwnd);
                NativeMethods.BringWindowToTop(hwnd);
            }
            finally
            {
                if (attached)
                    NativeMethods.AttachThreadInput(myThread, fgThread, false);
            }

            if (!ok)
            {
                // Last resort: a synthetic ALT key press releases the foreground lock.
                NativeMethods.keybd_event(0x12, 0, 0, UIntPtr.Zero);
                NativeMethods.keybd_event(0x12, 0, 2, UIntPtr.Zero);
                ok = NativeMethods.SetForegroundWindow(hwnd);
            }

            return ok;
        }
        catch
        {
            return false;
        }
    }

    public static void Minimize(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWMINIMIZED);
    }

    public static void Restore(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
    }

    public static void MoveResize(IntPtr hwnd, int x, int y, int w, int h)
    {
        if (hwnd == IntPtr.Zero) return;
        if (NativeMethods.IsZoomed(hwnd) || NativeMethods.IsIconic(hwnd))
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);

        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    internal static bool TryGetRect(IntPtr hwnd, out NativeMethods.RECT rect)
    {
        rect = default;
        if (hwnd == IntPtr.Zero) return false;

        // DWMWA_EXTENDED_FRAME_BOUNDS (9) gives the visible bounds without the invisible resize border.
        if (NativeMethods.DwmGetWindowAttribute(hwnd, 9, out rect, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0)
            return true;

        return NativeMethods.GetWindowRect(hwnd, out rect);
    }

    /// <summary>Work area (in physical pixels) of the monitor nearest to the given window.</summary>
    internal static NativeMethods.RECT GetWorkArea(IntPtr hwnd, NativeMethods.RECT fallback)
    {
        var mon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (mon == IntPtr.Zero) return fallback;

        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(mon, ref info)) return fallback;
        return info.rcWork;
    }
}

