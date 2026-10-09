using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DepartureBoardSimulator.Services;

public sealed record MonitorDescriptor(string DeviceName, string Label, int Left, int Top, int Width, int Height, bool IsPrimary);

public static class MonitorService
{
    private const int MonitorInfoPrimary = 1;
    private static readonly nint HwndTopmost = new(-1);

    public static IReadOnlyList<MonitorDescriptor> GetMonitors()
    {
        var monitors = new List<MonitorDescriptor>();
        EnumDisplayMonitors(nint.Zero, nint.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(handle, ref info)) return true;
            var number = monitors.Count + 1;
            var primary = (info.Flags & MonitorInfoPrimary) != 0;
            monitors.Add(new MonitorDescriptor(
                info.DeviceName,
                $"画面 {number}  {info.Monitor.Right - info.Monitor.Left}×{info.Monitor.Bottom - info.Monitor.Top}" + (primary ? "（メイン）" : ""),
                info.Monitor.Left,
                info.Monitor.Top,
                info.Monitor.Right - info.Monitor.Left,
                info.Monitor.Bottom - info.Monitor.Top,
                primary));
            return true;
        }, nint.Zero);
        return monitors;
    }

    public static void PlaceFullscreen(Window window, MonitorDescriptor monitor)
    {
        window.WindowState = WindowState.Normal;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle, HwndTopmost, monitor.Left, monitor.Top, monitor.Width, monitor.Height,
            SetWindowPosFlags.ShowWindow | SetWindowPosFlags.FrameChanged);
    }

    private delegate bool MonitorEnumProc(nint monitor, nint hdc, nint rect, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, SetWindowPosFlags flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfoEx
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [Flags]
    private enum SetWindowPosFlags : uint
    {
        ShowWindow = 0x0040,
        FrameChanged = 0x0020
    }
}
