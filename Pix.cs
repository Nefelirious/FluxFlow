using System.Drawing.Imaging;

namespace FluxFlow;

/// <summary>
/// A small picture kept as plain bytes (B, G, R, A for every pixel, row after row), so the "reading" code that
/// looks at the game (minimap, mob health bars) is simple, fast and can be tested without a screen.
/// </summary>
sealed class PixFrame
{
    public readonly int W;
    public readonly int H;
    public readonly byte[] Bgra;

    public PixFrame(int w, int h)
    {
        W = w;
        H = h;
        Bgra = new byte[w * h * 4];
    }

    public PixFrame(int w, int h, byte[] bgra)
    {
        if (bgra.Length < w * h * 4) throw new ArgumentException("picture data is too short");
        W = w;
        H = h;
        Bgra = bgra;
    }

    /// <summary>Red, green and blue of one pixel (no bounds check, the caller keeps inside the picture).</summary>
    public void Get(int x, int y, out int r, out int g, out int b)
    {
        int i = (y * W + x) * 4;
        b = Bgra[i];
        g = Bgra[i + 1];
        r = Bgra[i + 2];
    }

    public void Set(int x, int y, int r, int g, int b)
    {
        int i = (y * W + x) * 4;
        Bgra[i] = (byte)b;
        Bgra[i + 1] = (byte)g;
        Bgra[i + 2] = (byte)r;
        Bgra[i + 3] = 255;
    }

    /// <summary>Copies a picture out of a Bitmap (any pixel format).</summary>
    public static PixFrame FromBitmap(Bitmap bmp)
    {
        var frame = new PixFrame(bmp.Width, bmp.Height);
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bmp.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, frame.Bgra, y * bmp.Width * 4, bmp.Width * 4);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return frame;
    }

    /// <summary>Copies a rectangle out of this picture (parts outside are left black).</summary>
    public PixFrame Crop(int x0, int y0, int w, int h)
    {
        var res = new PixFrame(w, h);
        // the columns of the rectangle that are inside this picture: copied a whole row at a time
        int sx0 = Math.Max(0, x0), sx1 = Math.Min(W, x0 + w);
        if (sx1 <= sx0) return res;
        int rowBytes = (sx1 - sx0) * 4;
        for (int y = 0; y < h; y++)
        {
            int sy = y0 + y;
            if (sy < 0 || sy >= H) continue;
            Buffer.BlockCopy(Bgra, (sy * W + sx0) * 4, res.Bgra, (y * w + (sx0 - x0)) * 4, rowBytes);
        }
        return res;
    }

    /// <summary>
    /// Makes a new picture of the given size from this one with bilinear averaging (used to bring a window of any
    /// size to the 2560x1440 scale everything is measured at). Same size returns a plain copy.
    /// </summary>
    public PixFrame Resize(int w, int h)
    {
        if (w == W && h == H) return new PixFrame(W, H, (byte[])Bgra.Clone());
        var res = new PixFrame(w, h);
        double sx = (double)W / w, sy = (double)H / h;
        for (int y = 0; y < h; y++)
        {
            double fy = (y + 0.5) * sy - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(fy), 0, H - 1), y1 = Math.Min(y0 + 1, H - 1);
            double ty = Math.Clamp(fy - y0, 0, 1);
            for (int x = 0; x < w; x++)
            {
                double fx = (x + 0.5) * sx - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, W - 1), x1 = Math.Min(x0 + 1, W - 1);
                double tx = Math.Clamp(fx - x0, 0, 1);
                int o = (y * w + x) * 4;
                for (int c = 0; c < 3; c++)
                {
                    double top = Bgra[(y0 * W + x0) * 4 + c] * (1 - tx) + Bgra[(y0 * W + x1) * 4 + c] * tx;
                    double bot = Bgra[(y1 * W + x0) * 4 + c] * (1 - tx) + Bgra[(y1 * W + x1) * 4 + c] * tx;
                    res.Bgra[o + c] = (byte)Math.Round(top * (1 - ty) + bot * ty);
                }
                res.Bgra[o + 3] = 255;
            }
        }
        return res;
    }

    /// <summary>Turns the picture into a Bitmap (for the F9 debug picture).</summary>
    public Bitmap ToBitmap()
    {
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < H; y++)
                System.Runtime.InteropServices.Marshal.Copy(Bgra, y * W * 4, data.Scan0 + y * data.Stride, W * 4);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }
}
