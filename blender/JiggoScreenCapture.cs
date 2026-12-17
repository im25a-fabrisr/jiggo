using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

internal sealed class JiggoDisplay
{
    internal string Device { get; private set; }
    internal string Label { get; private set; }
    internal Drawing.Rectangle Bounds { get; private set; }

    internal JiggoDisplay(string device, string label, Drawing.Rectangle bounds)
    {
        Device = device;
        Label = label;
        Bounds = bounds;
    }
}

internal sealed class JiggoScreenshot
{
    internal const int LongestEdge = 1440;
    internal readonly byte[] Jpeg;
    internal readonly int Width, Height;
    internal readonly string Label;

    internal JiggoScreenshot(byte[] jpeg, int width, int height, string label)
    {
        Jpeg = jpeg;
        Width = width;
        Height = height;
        Label = label;
    }

    internal BitmapSource MakeThumbnail()
    {
        using (var stream = new MemoryStream(Jpeg, false))
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.DecodePixelWidth = Math.Min(Width, 330);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
    }
}

internal static class JiggoScreenCapture
{
    private delegate bool DisplayVisitor(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr state);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinMonitor
    {
        public int Size;
        public WinRect Display, WorkArea;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr rect, DisplayVisitor visitor, IntPtr state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref WinMonitor info);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    internal static IReadOnlyList<JiggoDisplay> Displays()
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { return PhysicalDisplays(); }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }

    private static JiggoDisplay[] PhysicalDisplays()
    {
        var monitors = new List<WinMonitor>();
        var ok = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, hdc, rect, state) =>
        {
            var info = new WinMonitor { Size = Marshal.SizeOf(typeof(WinMonitor)) };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add(info);
            return true;
        }, IntPtr.Zero);
        if (!ok || monitors.Count == 0)
            throw new JiggoChatError("Windows konnte keinen Bildschirm für die Aufnahme finden.");
        return monitors.OrderByDescending(m => (m.Flags & 1) != 0).ThenBy(m => m.Display.Left).ThenBy(m => m.Display.Top)
            .Select((m, i) => new JiggoDisplay(m.Device, "Bildschirm " + (i + 1),
                Drawing.Rectangle.FromLTRB(m.Display.Left, m.Display.Top, m.Display.Right, m.Display.Bottom)))
            .Where(display => display.Bounds.Width > 0 && display.Bounds.Height > 0).ToArray();
    }

    internal static JiggoScreenshot Capture(JiggoDisplay selected)
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            var actual = PhysicalDisplays().FirstOrDefault(display => display.Device == selected.Device);
            if (actual == null)
                throw new JiggoChatError("Der ausgewählte Bildschirm ist nicht mehr verfügbar.");
            return CaptureRegion(actual.Bounds, selected.Label);
        }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }

    private static JiggoScreenshot CaptureRegion(Drawing.Rectangle bounds, string label)
    {
        DwmFlush();
        using (var pixels = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format24bppRgb))
        using (var graphics = Drawing.Graphics.FromImage(pixels))
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
            return Encode(pixels, label);
        }
    }

    internal static JiggoScreenshot Encode(Drawing.Bitmap pixels, string label)
    {
        double scale = Math.Min(1, (double)JiggoScreenshot.LongestEdge / Math.Max(pixels.Width, pixels.Height));
        int width = Math.Max(1, (int)Math.Round(pixels.Width * scale));
        int height = Math.Max(1, (int)Math.Round(pixels.Height * scale));
        using (var resized = new Drawing.Bitmap(width, height, Imaging.PixelFormat.Format24bppRgb))
        using (var canvas = Drawing.Graphics.FromImage(resized))
        using (var output = new MemoryStream())
        using (var parameters = new Imaging.EncoderParameters(1))
        {
            canvas.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            canvas.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            canvas.DrawImage(pixels, new Drawing.Rectangle(0, 0, width, height));
            var codec = Imaging.ImageCodecInfo.GetImageEncoders().First(encoder => encoder.FormatID == Imaging.ImageFormat.Jpeg.Guid);
            parameters.Param[0] = new Imaging.EncoderParameter(Imaging.Encoder.Quality, 78L);
            resized.Save(output, codec, parameters);
            return new JiggoScreenshot(output.ToArray(), width, height, label);
        }
    }
}
