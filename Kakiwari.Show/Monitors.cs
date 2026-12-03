using System.Runtime.InteropServices;
using System.Windows;

namespace Kakiwari.Show;

/// <summary>The monitors, in pixels, primary first: where the audience window and the presenter window go.</summary>
internal static class Monitors
{
    /// <param name="Number">The number Windows gives the display (<c>\\.\DISPLAY2</c> is 2), as people see it in the display settings.</param>
    public sealed record Monitor(Int32Rect Bounds, bool Primary, int Number)
    {
        public bool Landscape => Bounds.Width >= Bounds.Height;
        public override string ToString() => $"{Number}: {Bounds.Width}×{Bounds.Height}";
    }

    public static List<Monitor> All()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(handle, ref info))
            {
                var r = info.Monitor;
                var digits = new string(info.Device.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
                list.Add(new Monitor(new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (info.Flags & 1) != 0,
                    int.TryParse(digits, out var n) ? n : list.Count + 1));
            }
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.Number).ToList();
    }

    /// <summary>The set of monitors as a key: their places and sizes. A saved arrangement is for this set only.</summary>
    public static string Signature(IEnumerable<Monitor> monitors) =>
        string.Join(";", monitors.OrderBy(m => m.Number).Select(m => $"{m.Number}@{m.Bounds.X},{m.Bounds.Y},{m.Bounds.Width}x{m.Bounds.Height}"));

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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
