using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// Counts the XP you gain. Twice a second it looks at the small "EXP current / max" line on the screen of the
/// Roblox window that is in front, reads the numbers (see <see cref="XpReader"/>) and gives them to the
/// <see cref="XpTracker"/>.
///
/// It only takes a tiny screenshot of that one line of the screen. It doesn't touch the game, doesn't send any
/// input, and does nothing while no Roblox window is in front.
/// </summary>
sealed class XpMeter : IDisposable
{
    public XpTracker Tracker { get; } = new();

    public bool IsRunning => _thread != null;

    /// <summary>A short sentence about what it is doing right now, for the window.</summary>
    public string Status => _status;

    volatile string _status = "Off";
    Thread? _thread;
    CancellationTokenSource? _cts;

    public void Start()
    {
        if (_thread != null) return;

        _status = "Starting...";
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _thread = new Thread(() => Loop(token)) { IsBackground = true, Name = "FluxFlow XP counter" };
        _thread.Start();
    }

    public void Stop()
    {
        if (_thread == null) return;

        _cts?.Cancel();
        _thread.Join(1500);
        _thread = null;
        _cts?.Dispose();
        _cts = null;
        _status = "Off";
    }

    public void Dispose() => Stop();

    void Loop(CancellationToken ct)
    {
        // Same physical-pixel coordinates as Auto-fish and Auto-attack.
        SetThreadDpiAwarenessContext(new IntPtr(-4));   // PER_MONITOR_AWARE_V2

        var clock = Stopwatch.StartNew();
        HashSet<int> robloxPids = new();
        long nextPidRefresh = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                long now = clock.ElapsedMilliseconds;
                if (now >= nextPidRefresh)
                {
                    robloxPids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
                    nextPidRefresh = now + 2000;
                }

                ReadOnce(robloxPids);
            }
            catch (Exception)
            {
                _status = "Can't read the screen right now.";
            }

            Thread.Sleep(500);
        }
    }

    void ReadOnce(HashSet<int> robloxPids)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (!AutoFisher.TryGetClientArea(hwnd, robloxPids, out Rectangle client) || client.Height < 360)
        {
            _status = "Waiting: no Roblox window is in front.";
            return;
        }

        // Everything was measured at 2560x1440; other window sizes are scaled to that.
        double scale = client.Height / (double)XpReader.RefHeight;
        Rectangle roi = XpReader.RoiRef;
        int x = client.X + (int)Math.Round(roi.X * scale);
        int y = client.Y + (int)Math.Round(roi.Y * scale);
        int w = Math.Max(8, (int)Math.Round(roi.Width * scale));
        int h = Math.Max(8, (int)Math.Round(roi.Height * scale));

        using var shot = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(shot))
        {
            g.CopyFromScreen(x, y, 0, 0, shot.Size, CopyPixelOperation.SourceCopy);
        }

        byte[] lum = ToReferenceLuminance(shot, roi.Width, roi.Height);

        if (XpReader.TryParse(lum, roi.Width, roi.Height, out long current, out long max))
        {
            Tracker.Feed(current, max, DateTime.UtcNow);
            _status = "Reading your XP.";
        }
        else
        {
            _status = "Can't find the EXP line (is the game window its usual size?).";
        }
    }

    /// <summary>Grayscale copy of the picture, scaled to the reference size the templates were made at.</summary>
    static byte[] ToReferenceLuminance(Bitmap bmp, int refWidth, int refHeight)
    {
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[Math.Abs(data.Stride) * bmp.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

            int stride = Math.Abs(data.Stride);
            double Lum(int px, int py)
            {
                px = Math.Clamp(px, 0, bmp.Width - 1);
                py = Math.Clamp(py, 0, bmp.Height - 1);
                int i = py * stride + px * 4;   // B, G, R, A
                return 0.299 * pixels[i + 2] + 0.587 * pixels[i + 1] + 0.114 * pixels[i];
            }

            var result = new byte[refWidth * refHeight];
            for (int ry = 0; ry < refHeight; ry++)
            {
                // Position of this reference pixel's centre in the captured picture (bilinear sampling).
                double sy = (ry + 0.5) * bmp.Height / refHeight - 0.5;
                int y0 = (int)Math.Floor(sy);
                double fy = sy - y0;

                for (int rx = 0; rx < refWidth; rx++)
                {
                    double sx = (rx + 0.5) * bmp.Width / refWidth - 0.5;
                    int x0 = (int)Math.Floor(sx);
                    double fx = sx - x0;

                    double top = Lum(x0, y0) * (1 - fx) + Lum(x0 + 1, y0) * fx;
                    double bottom = Lum(x0, y0 + 1) * (1 - fx) + Lum(x0 + 1, y0 + 1) * fx;
                    result[ry * refWidth + rx] = (byte)Math.Clamp(Math.Round(top * (1 - fy) + bottom * fy), 0, 255);
                }
            }
            return result;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
}
