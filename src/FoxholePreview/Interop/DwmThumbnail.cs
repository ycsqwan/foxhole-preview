namespace FoxholePreview.Interop;

/// <summary>
/// One DWM thumbnail registration. The destination must be a top-level window of this
/// process (a child HWND is not painted by DWM), which is why every preview gets its
/// own window - same approach as EVE-O Preview.
/// </summary>
internal sealed class DwmThumbnail : IDisposable
{
    private const int TNP_RECTDESTINATION = 0x00000001;
    private const int TNP_OPACITY = 0x00000004;
    private const int TNP_VISIBLE = 0x00000008;
    private const int TNP_SOURCECLIENTAREAONLY = 0x00000010;

    private IntPtr _handle;

    public bool IsValid => _handle != IntPtr.Zero;

    public bool Register(IntPtr destination, IntPtr source)
    {
        Dispose();

        if (destination == IntPtr.Zero || source == IntPtr.Zero) return false;
        if (!NativeMethods.IsWindow(source) || !NativeMethods.IsWindowVisible(source)) return false;

        try
        {
            if (NativeMethods.DwmRegisterThumbnail(destination, source, out _handle) != 0)
            {
                _handle = IntPtr.Zero;
                return false;
            }
        }
        catch
        {
            _handle = IntPtr.Zero;
        }

        return _handle != IntPtr.Zero;
    }

    public void Update(NativeMethods.RECT destination, double opacity, bool visible)
    {
        if (_handle == IntPtr.Zero) return;

        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = TNP_RECTDESTINATION | TNP_OPACITY | TNP_VISIBLE | TNP_SOURCECLIENTAREAONLY,
            rcDestination = destination,
            opacity = (byte)Math.Clamp((int)Math.Round(opacity * 255.0), 0, 255),
            fVisible = visible,
            fSourceClientAreaOnly = true,
        };

        try
        {
            NativeMethods.DwmUpdateThumbnailProperties(_handle, ref props);
        }
        catch
        {
            // DWM can disappear (session switch); the next refresh re-registers
        }
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;

        try
        {
            NativeMethods.DwmUnregisterThumbnail(_handle);
        }
        catch
        {
            // ignore
        }

        _handle = IntPtr.Zero;
    }
}

