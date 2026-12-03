using System.Runtime.InteropServices;
using System.Windows;

namespace Kakiwari.Show;

/// <summary>The monitors, in pixels, primary first: where the audience window and the presenter window go.</summary>
internal static class Monitors
{
    public sealed record Monitor(Int32Rect Bounds, bool Primary);

    public static List<Monitor> All()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info))
            {
                var r = info.Monitor;
                list.Add(new Monitor(new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (info.Flags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.Primary).ToList();
    }

    /// <summary>
    /// Puts a window on a monitor and makes it fill it. The window is moved there first (in pixels,
    /// through the native handle, so DPI differences between monitors do not matter) and then maximized,
    /// which Windows does on the monitor the window stands on.
    /// </summary>
    public static void Fill(Window window, Monitor monitor)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        window.WindowState = WindowState.Normal;
        SetWindowPos(handle, IntPtr.Zero, monitor.Bounds.X + 40, monitor.Bounds.Y + 40, 800, 450, 0x0004 /* SWP_NOZORDER */);
        window.WindowState = WindowState.Maximized;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
