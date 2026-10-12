using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace XiaoQiangPet.Services;

public sealed class DesktopWorkAreaService
{
    private const uint MonitorDefaultToNearest = 2;

    public Rect GetNearest(Visual visual, Rect windowBounds)
    {
        try
        {
            var source = PresentationSource.FromVisual(visual);
            var toDevice = source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
            var fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var center = new Point(windowBounds.Left + windowBounds.Width / 2, windowBounds.Top + windowBounds.Height / 2);
            var deviceCenter = toDevice.Transform(center);
            var monitor = MonitorFromPoint(
                new NativePoint((int)Math.Round(deviceCenter.X), (int)Math.Round(deviceCenter.Y)),
                MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero) return SystemParameters.WorkArea;

            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
            var topLeft = fromDevice.Transform(new Point(info.Work.Left, info.Work.Top));
            var bottomRight = fromDevice.Transform(new Point(info.Work.Right, info.Work.Bottom));
            var width = Math.Max(1, bottomRight.X - topLeft.X);
            var height = Math.Max(1, bottomRight.Y - topLeft.Y);
            return new Rect(topLeft.X, topLeft.Y, width, height);
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }
}
