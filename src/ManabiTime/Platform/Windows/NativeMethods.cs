using System.Runtime.InteropServices;

namespace ManabiTime.Platform.Windows;

internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom);

internal static class NativeMethods
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);

    public static IReadOnlyList<(IntPtr Handle, ScreenRect Bounds)> GetMonitors()
    {
        var monitors = new List<(IntPtr, ScreenRect)>();
        bool succeeded = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
            (IntPtr monitor, IntPtr _, ref Rect bounds, IntPtr _) =>
            {
                monitors.Add((monitor, new ScreenRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)));
                return true;
            },
            IntPtr.Zero);
        if (!succeeded)
        {
            throw new InvalidOperationException("Failed to enumerate monitors.");
        }

        return monitors;
    }

    public static IntPtr GetMonitorForWindow(IntPtr window) =>
        MonitorFromWindow(window, MonitorDefaultToNearest);

    // Uses physical coordinates from EnumDisplayMonitors so mixed-DPI monitors line up exactly.
    public static void PlaceTopmost(IntPtr window, ScreenRect bounds)
    {
        if (!SetWindowPos(window, HwndTopmost, bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, SwpNoActivate))
        {
            throw new InvalidOperationException("Failed to position the screen cover.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect bounds, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
