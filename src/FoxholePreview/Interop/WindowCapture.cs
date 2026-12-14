using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FoxholePreview.Interop;

/// <summary>
/// Last-resort fallback when DWM thumbnails are unavailable: grab the client area with
/// PrintWindow (works for most DWM-composited windows) and fall back to BitBlt.
/// </summary>
internal static class WindowCapture
{
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const uint SRCCOPY = 0x00CC0020;

    public static BitmapSource? Capture(IntPtr source)
    {
        try
        {
            if (source == IntPtr.Zero || !NativeMethods.IsWindow(source)) return null;
            if (!NativeMethods.IsWindowVisible(source) || NativeMethods.IsIconic(source)) return null;

            if (!NativeMethods.GetClientRect(source, out var rect)) return null;
            int width = rect.Width;
            int height = rect.Height;
            if (width < 4 || height < 4) return null;

            IntPtr sourceDc = NativeMethods.GetDC(source);
            if (sourceDc == IntPtr.Zero) return null;

            IntPtr memDc = NativeMethods.CreateCompatibleDC(sourceDc);
            IntPtr bitmap = NativeMethods.CreateCompatibleBitmap(sourceDc, width, height);

            if (memDc == IntPtr.Zero || bitmap == IntPtr.Zero)
            {
                if (bitmap != IntPtr.Zero) NativeMethods.DeleteObject(bitmap);
                if (memDc != IntPtr.Zero) NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(source, sourceDc);
                return null;
            }

            IntPtr old = NativeMethods.SelectObject(memDc, bitmap);
            bool ok = NativeMethods.PrintWindow(source, memDc, PW_RENDERFULLCONTENT);
            if (!ok)
            {
                NativeMethods.BitBlt(memDc, 0, 0, width, height, sourceDc, 0, 0, SRCCOPY);
            }

            NativeMethods.SelectObject(memDc, old);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(source, sourceDc);

            var image = Imaging.CreateBitmapSourceFromHBitmap(
                bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();

            NativeMethods.DeleteObject(bitmap);
            return image;
        }
        catch
        {
            return null;
        }
    }
}

