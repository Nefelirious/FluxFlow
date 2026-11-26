namespace FluxFlow;

/// <summary>
/// Sees Everveil's "The lava burns! / Get out of the fire" warning at the top of the screen, from a picture of the game
/// window (at the 2560x1440 scale). It only looks at pixels.
///
/// The warning is a crimson box with a thin gold line along its top, about 450 px wide. Inside are two lines of text:
/// "The lava burns!" in cream (about 132 px wide) and "Get out of the fire" in gold (about 107 px wide). Other warnings may
/// use the same box, so the two text widths are checked too (no text reading, like the monster names in MobFinder).
/// </summary>
static class LavaBanner
{
    /// <summary>The part of the 2560x1440 window that is searched (the warning slides in around y 120).</summary>
    public static readonly Rectangle Area = new(960, 80, 640, 160);

    const int MinLine = 380;        // gold pixels in the top line (it is about 450 px long)
    const int TitleWidth = 132, SubtitleWidth = 107, WidthSlack = 8;

    static bool IsGold(int r, int g, int b) => r >= 200 && g >= 150 && g <= 215 && b >= 80 && b <= 135 && r - b >= 70;
    static bool IsCream(int r, int g, int b) => r >= 215 && g >= 195 && b >= 150;
    // crimson: more blue than green (most red things in the game have no blue at all)
    static bool IsCrimson(int r, int g, int b) => r >= 110 && b > g && r >= 2 * g && b <= 110;

    /// <summary>Is the warning on this picture of <see cref="Area"/> (640x160 at the 1440 scale)?</summary>
    public static bool Seen(PixFrame f)
    {
        for (int top = 0; top + 60 < f.H; top++)
        {
            // 1. the gold line along the top of the box
            int count = 0, x0 = int.MaxValue, x1 = -1;
            for (int x = 0; x < f.W; x++)
            {
                f.Get(x, top, out int r, out int g, out int b);
                if (!IsGold(r, g, b)) continue;
                count++;
                x0 = Math.Min(x0, x);
                x1 = Math.Max(x1, x);
            }
            if (count < MinLine) continue;

            // 2. a crimson box under it
            int crimsonRows = 0;
            for (int y = top + 4; y <= top + 64 && y < f.H; y++)
            {
                int c = 0;
                for (int x = x0; x <= x1; x++)
                {
                    f.Get(x, y, out int r, out int g, out int b);
                    if (IsCrimson(r, g, b)) c++;
                }
                if (c >= 300) crimsonRows++;      // rows with text have less (the letters and their outline)
            }
            if (crimsonRows < 40) continue;

            // 3. the two lines of text, by width, in the middle of the box
            int mid = (x0 + x1) / 2;
            if (!TextWidth(f, x0 + 10, x1 - 10, top + 9, top + 30, IsCream, out int tw, out int tc)) continue;
            if (!TextWidth(f, x0 + 10, x1 - 10, top + 42, top + 60, IsGold, out int sw, out int sc)) continue;
            if (Math.Abs(tw - TitleWidth) > WidthSlack || Math.Abs(sw - SubtitleWidth) > WidthSlack) continue;
            if (Math.Abs(tc - mid) > 12 || Math.Abs(sc - mid) > 12) continue;
            return true;
        }
        return false;
    }

    static bool TextWidth(PixFrame f, int x0, int x1, int y0, int y1, Func<int, int, int, bool> isText, out int width, out int center)
    {
        int left = int.MaxValue, right = -1, hits = 0;
        for (int y = Math.Max(0, y0); y <= y1 && y < f.H; y++)
            for (int x = Math.Max(0, x0); x <= x1 && x < f.W; x++)
            {
                f.Get(x, y, out int r, out int g, out int b);
                if (!isText(r, g, b)) continue;
                hits++;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
        width = right - left + 1;
        center = (left + right) / 2;
        return hits >= 20;
    }

    /// <summary>Brings a picture of <see cref="Area"/>, grabbed from a window of any size, to the 1440 scale.</summary>
    public static PixFrame ToRef(PixFrame shot)
    {
        // a window a pixel or two off 2560x1440 is only cropped (resizing by a tiny factor smears thin lines)
        if (Math.Abs(shot.W - Area.Width) <= Area.Width / 100 && Math.Abs(shot.H - Area.Height) <= Area.Height / 50)
            return shot.Crop(0, 0, Area.Width, Area.Height);
        return shot.Resize(Area.Width, Area.Height);
    }

    /// <summary>The part of a window this big that holds <see cref="Area"/>, in the window's own pixels.</summary>
    public static Rectangle AreaIn(Size window)
    {
        double s = window.Height / 1440.0;
        int x = (int)Math.Round(window.Width / 2.0 + (Area.X - 1280) * s);   // centred on the window
        return new Rectangle(x, (int)Math.Round(Area.Y * s), (int)Math.Round(Area.Width * s), (int)Math.Round(Area.Height * s));
    }

    /// <summary>Is the warning on this picture of the whole game window?</summary>
    public static bool SeenInWindow(PixFrame window)
    {
        Rectangle a = AreaIn(new Size(window.W, window.H));
        return Seen(ToRef(window.Crop(a.X, a.Y, a.Width, a.Height)));
    }
}
