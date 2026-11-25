using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// A small picture of the game for Discord alerts and reports, so you can see from your phone what is going on.
///
/// Only the Roblox window is in the picture, never the rest of your screen: Windows is asked to draw just that window
/// (this also works when other windows are on top of it). If Windows can't do that, the screen is only copied when
/// the Roblox window is the one in front, so no other app can end up in the picture.
/// </summary>
static class GameShot
{
    const int MaxWidth = 1280;
    const uint PwClientOnly = 1, PwRenderFullContent = 2;

    /// <summary>
    /// JPEG of a Roblox window: the one of <paramref name="pid"/> if given, else the Roblox window in front, else the first
    /// one. Null when there is no usable picture (no Roblox window, minimized, ...). Safe to call from any thread.
    /// </summary>
    public static byte[]? Capture(int pid = 0)
    {
        byte[]? result = null;
        var worker = new Thread(() =>
        {
            try { result = Core(pid); }
            catch { result = null; }   // a missing picture must never break an alert
        }) { IsBackground = true, Name = "FluxFlow screenshot" };
        worker.Start();
        return worker.Join(8000) ? result : null;
    }

    static byte[]? Core(int pid)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));   // real pixels, like the other tools; this thread lives for one picture
        var pids = RobloxApi.GetInstances().Select(i => i.Pid).ToList();
        if (pids.Count == 0) return null;

        IntPtr hwnd = IntPtr.Zero;
        if (pid != 0 && pids.Contains(pid)) hwnd = AntiAfk.GetMainWindow(pid);
        if (hwnd == IntPtr.Zero)
        {
            IntPtr front = GetForegroundWindow();
            GetWindowThreadProcessId(front, out uint frontPid);
            if (pids.Contains((int)frontPid)) hwnd = front;
        }
        foreach (int p in pids)
        {
            if (hwnd != IntPtr.Zero) break;
            hwnd = AntiAfk.GetMainWindow(p);
        }
        if (hwnd == IntPtr.Zero || IsIconic(hwnd) || !GetClientRect(hwnd, out RECT rect)) return null;

        int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
        if (w < 200 || h < 150) return null;

        using var shot = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        bool drawn;
        using (Graphics g = Graphics.FromImage(shot))
        {
            IntPtr hdc = g.GetHdc();
            try { drawn = PrintWindow(hwnd, hdc, PwClientOnly | PwRenderFullContent); }
            finally { g.ReleaseHdc(hdc); }
        }

        if (!drawn || LooksBlack(shot))
        {
            if (GetForegroundWindow() != hwnd) return null;   // copying the screen now could show another app
            var origin = new POINT();
            if (!ClientToScreen(hwnd, ref origin)) return null;
            using Graphics g = Graphics.FromImage(shot);
            g.CopyFromScreen(origin.X, origin.Y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }

        return ToJpeg(shot);
    }

    static bool LooksBlack(Bitmap bmp)
    {
        int dark = 0, total = 0;
        for (int y = bmp.Height / 20; y < bmp.Height; y += Math.Max(1, bmp.Height / 20))
            for (int x = bmp.Width / 20; x < bmp.Width; x += Math.Max(1, bmp.Width / 20))
            {
                Color c = bmp.GetPixel(x, y);
                total++;
                if (Math.Max(c.R, Math.Max(c.G, c.B)) < 10) dark++;
            }
        return total == 0 || dark >= total * 98 / 100;
    }

    static byte[] ToJpeg(Bitmap shot)
    {
        Bitmap small = shot;
        if (shot.Width > MaxWidth)
        {
            small = new Bitmap(MaxWidth, Math.Max(1, shot.Height * MaxWidth / shot.Width));
            using Graphics g = Graphics.FromImage(small);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(shot, 0, 0, small.Width, small.Height);
        }
        try
        {
            ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var options = new EncoderParameters(1);
            options.Param[0] = new EncoderParameter(Encoder.Quality, 75L);
            using var mem = new MemoryStream();
            small.Save(mem, jpeg, options);
            return mem.ToArray();
        }
        finally
        {
            if (!ReferenceEquals(small, shot)) small.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
}
