namespace FluxFlow;

/// <summary>
/// Finds the health bars that hang over monsters in Everveil's 3D view, from a picture of the game window
/// (at the 2560x1440 scale). It only looks at pixels.
///
/// Every monster has a name line ("Lv 62 Imp") and under it a bar with a thin orange-brown frame. The frame is always
/// the same size on screen (about 130 px wide and 15 px tall at 2560x1440, whatever the distance) and the same colour
/// for every monster, and it does not change when the monster loses HP. So the bar is found by its frame:
/// a long horizontal line in the frame colour, with a second one 14 px lower, and the red fill between them.
/// A monster further away is higher up on screen; one close to the player is lower.
/// </summary>
static class MobFinder
{
    /// <summary>
    /// A bar: the middle of its frame, the y of its top line, and how full it is (0 to 1). LabelWidth is how wide the name
    /// line above it is ("Lv 62 Imp" is about 57 px, "Lv 75 Demon Brute" about 107 px; 0 = could not be measured) and
    /// LabelWarm says the name is orange instead of cream. Together they tell monster types apart without reading text.
    /// </summary>
    public readonly record struct Bar(float CenterX, float TopY, float Hp, int LabelWidth = 0, bool LabelWarm = false);

    const int FrameHeight = 14;     // distance between the top line and the bottom line of the frame
    const int FullWidth = 130;      // width of the frame's top line when nothing covers it
    const int MinTopRun = 40;       // shortest piece of top line we trust (the name text or effects can cover parts)
    const int HudLeft = 2150, HudBottom = 300;     // the minimap and the area name, top right (rows of the band)

    // The bars are lit by the scene, so their brightness changes a lot: dark red in Purgatory's event light, bright orange
    // next to a burning tree. Only the hue is checked. The frame is orange: green between 17% and 78% of red, almost no
    // blue. The fill is red: green under a quarter of red.
    // A "charged" monster (a mutation) has steel-blue frame lines instead (about 56,94,123): blue strongest, green about
    // three quarters of it, red about half; in cyan light on the ground brighter and greener (83,151,168: green 90% of
    // blue). The cyan glow under charged monsters is close to that, but has no red fill between two lines, so it is no bar.
    static bool IsFrame(int r, int g, int b) =>
        (r >= 70 && b * 8 <= r + 8 && g * 100 >= r * 17 && g * 100 <= r * 78) ||
        (b >= 80 && b <= 210 && g * 100 >= b * 62 && g * 100 <= b * 94 && r * 100 >= b * 30 && r * 100 <= b * 70);
    static bool IsFill(int r, int g, int b) => r >= 80 && g * 4 <= r && b * 5 <= r;
    static float Orange(int r, int g) => r <= 0 ? 0f : g / (float)r;

    // The end-game areas (The Burning Sands, The Blue City) show the bars in other light again: the frame is gold
    // (about 141,123,57 in the dark city, 175,107,50 over bright sand) and the fill a paler red (149,49,46; 205,84,55).
    // Gold like that is also the colour of sand, so a gold pixel only counts as a frame line when the bar's inside is two
    // rows further in: red fill, or the dark empty part of a hurt monster's bar. These bars are looked for in a second
    // pass, so the bars the first pass finds (and what it leaves alone) do not change.
    static bool IsGold(int r, int g, int b) => r >= 70 && g <= r && b <= g && g * 100 >= r * 50 && b * 100 <= r * 72;
    static bool IsPaleFill(int r, int g, int b) => r >= 80 && g * 100 <= r * 47 && b * 100 <= r * 50;
    static bool IsInside(int r, int g, int b) => IsPaleFill(r, g, b) || (r < 45 && g < 45 && b < 45);

    // What each pixel is, worked out once per picture: both passes look at every pixel.
    const byte CFrame = 1, CGold = 2, CInside = 4;

    [ThreadStatic] static byte[]? clsBuffer;

    static byte[] Classify(PixFrame f)
    {
        int n = f.W * f.H;
        var cls = clsBuffer is { } buf && buf.Length >= n ? buf : (clsBuffer = new byte[n]);
        byte[] px = f.Bgra;
        for (int i = 0, p = 0; i < n; i++, p += 4)
        {
            int b = px[p], g = px[p + 1], r = px[p + 2];
            byte c = IsFrame(r, g, b) ? CFrame : (byte)0;     // (a charged bar's blue frame can have little red)
            if (r < 70) c |= r < 45 && g < 45 && b < 45 ? CInside : (byte)0;     // too dark for gold or fill
            else if (IsGold(r, g, b)) c |= CGold;
            else if (IsPaleFill(r, g, b)) c |= CInside;
            cls[i] = c;
        }
        return cls;
    }

    /// <summary>Is (x, y) a frame line? <paramref name="inward"/> is +2 for a top line, -2 for a bottom line: where the
    /// bar's inside is. The second pass (<paramref name="gold"/>) wants a gold line with the inside next to it.</summary>
    static bool IsLine(PixFrame f, byte[] cls, int x, int y, int inward, bool gold)
    {
        byte c = cls[y * f.W + x];
        if (!gold) return (c & CFrame) != 0;
        if ((c & CGold) == 0) return false;
        int yi = y + inward;
        return yi >= 0 && yi < f.H && (cls[yi * f.W + x] & CInside) != 0;
    }

    /// <summary>
    /// Is column x part of a bar whose top line is at row top and bottom line at row bottom? Both lines are frame-coloured
    /// there and everything between them is clearly redder than the lines (the fill, or the dark empty part of a hurt
    /// monster's bar). Fire and lava next to a bar are orange from top to bottom, so they fail this.
    /// </summary>
    static bool IsBarColumn(PixFrame f, byte[] cls, int x, int top, int bottom, bool gold)
    {
        if (!IsLine(f, cls, x, top, 2, gold) || !IsLine(f, cls, x, bottom, -2, gold)) return false;
        f.Get(x, top, out int r, out int g, out int b);
        float lines = Orange(r, g);
        f.Get(x, bottom, out r, out g, out b);
        lines = Math.Min(lines, Orange(r, g));
        for (int y = top + 2; y <= bottom - 2; y++)
        {
            f.Get(x, y, out r, out g, out b);
            if (r >= 40 && Orange(r, g) > lines - 0.08f) return false;
        }
        return true;
    }

    /// <summary>
    /// Is column x one of a frame's short sides: frame-coloured from just under the top line to just over the bottom line
    /// (and not a bar column)? Two bars side by side have two sides between them; a bar never has one inside.
    /// </summary>
    static bool IsSide(PixFrame f, int x, int top, int bottom, bool gold = false)
    {
        for (int y = top + 2; y <= bottom - 2; y++)
        {
            f.Get(x, y, out int r, out int g, out int b);
            if (!IsFrame(r, g, b) && !(gold && IsGold(r, g, b))) return false;
        }
        return true;
    }

    // name text: cream ("Lv 62 Imp") or orange ("Lv 75 Demon Brute"); the dark red sky and the red bar fill are neither
    static bool IsCreamText(int r, int g, int b) => r >= 110 && g >= 85 && b >= 50 && r - b <= 115 && g - b >= 10 && r >= g;
    static bool IsOrangeText(int r, int g, int b) => r >= 90 && g >= 33 && b <= 45 && r - g >= 40 && g - b >= 30;

    const int LabelHalf = 140;      // look this far left and right of the bar's middle for the name
    const int LabelGap = 15;        // letters and words of one name are never further apart than this

    /// <summary>Width of the name line just above a bar (the text cluster nearest the middle), 0 if none.</summary>
    static int MeasureLabel(PixFrame f, float centerX, int topY, out bool warm)
    {
        warm = false;
        int y0 = topY - 16, y1 = topY - 2;
        int x0 = (int)centerX - LabelHalf, x1 = (int)centerX + LabelHalf;
        if (y0 < 0 || x0 < 0 || x1 >= f.W) return 0;

        var hasText = new bool[x1 - x0 + 1];
        var creamIn = new int[hasText.Length];
        var orangeIn = new int[hasText.Length];
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                f.Get(x, y, out int r, out int g, out int b);
                if (IsCreamText(r, g, b)) { creamIn[x - x0]++; hasText[x - x0] = true; }
                else if (IsOrangeText(r, g, b)) { orangeIn[x - x0]++; hasText[x - x0] = true; }
            }

        // the text column nearest the middle, then grow left and right while the gaps stay small
        int mid = (int)centerX - x0, start = -1;
        for (int d = 0; d <= LabelHalf && start < 0; d++)
        {
            if (mid - d >= 0 && hasText[mid - d]) start = mid - d;
            else if (mid + d < hasText.Length && hasText[mid + d]) start = mid + d;
        }
        if (start < 0) return 0;
        int left = start, right = start;
        for (int x = start - 1; x >= 0 && left - x <= LabelGap; x--) if (hasText[x]) left = x;
        for (int x = start + 1; x < hasText.Length && x - right <= LabelGap; x++) if (hasText[x]) right = x;
        if (left == 0 || right == hasText.Length - 1) return 0;      // runs off the edge: not one name, or cut off
        if (Math.Abs((left + right) / 2f - mid) > 25) return 0;      // a name sits over the middle of its bar

        int cream = 0, orange = 0;      // only the name's own columns (other things nearby can be orange)
        for (int x = left; x <= right; x++) { cream += creamIn[x]; orange += orangeIn[x]; }
        warm = orange > cream;
        return right - left + 1;
    }

    /// <summary>The part of the window that is searched for monsters, at the 2560x1440 scale: y from Band0 to Band0 + BandHeight.</summary>
    public const int Band0 = 120, BandHeight = 1160;

    /// <summary>The rows of a window this tall that hold the searched band (first row, number of rows), in the window's own pixels.</summary>
    public static (int Y, int H) BandRows(int windowHeight)
    {
        double s = windowHeight / 1440.0;
        int y0 = (int)Math.Round(Band0 * s), h = (int)Math.Round(BandHeight * s);
        return (y0, Math.Min(h, windowHeight - y0));
    }

    /// <summary>Brings a picture of the band, grabbed from a window of any size, to the 2560 x BandHeight scale.</summary>
    public static PixFrame BandToRef(PixFrame band)
    {
        // Already the right size (a 2560x1440 window): nothing to do. The band is a fresh picture that is only read.
        if (band.W == 2560 && band.H == BandHeight) return band;
        // A window a pixel or two off 2560x1440 (Windows often gives 2560x1441) is only cropped: resizing by such a tiny
        // factor shifts the rows by part of a pixel and smears the bars' 1-px frame lines into the rows next to them.
        if (Math.Abs(band.W - 2560) <= 2560 / 100 && Math.Abs(band.H - BandHeight) <= BandHeight / 100)
            return band.Crop(0, 0, 2560, BandHeight);
        return band.Resize(2560, BandHeight);
    }

    /// <summary>
    /// Finds the bars in a picture of the whole game window, the same way auto-walk does (only the band is searched).
    /// TopY is in window coordinates at the 1440 scale.
    /// </summary>
    public static List<Bar> FindInWindow(PixFrame window)
    {
        var (y0, h) = BandRows(window.H);
        PixFrame band = BandToRef(window.Crop(0, y0, window.W, h));
        return Find(band).Select(b => b with { TopY = b.TopY + Band0 }).ToList();
    }

    public static List<Bar> Find(PixFrame f)
    {
        var bars = new List<Bar>();
        if (f.W < 200 || f.H < 60) return bars;
        byte[] cls = Classify(f);
        Find(f, cls, bars, gold: false);
        Find(f, cls, bars, gold: true);
        return bars;
    }

    static void Find(PixFrame f, byte[] cls, List<Bar> bars, bool gold)
    {
        // 1. Pieces of long horizontal lines in the frame colour, per row (small gaps are bridged).
        var runsByRow = new List<(int y, int x0, int x1)>[f.H];
        for (int y = 0; y < f.H; y++)
        {
            int start = -1, last = -1;
            List<(int, int, int)>? list = null;
            for (int x = 0; x <= f.W; x++)
            {
                bool hit = false;
                if (x < f.W) hit = IsLine(f, cls, x, y, 2, gold);
                if (hit)
                {
                    if (start < 0) start = x;
                    last = x;
                }
                else if (start >= 0 && x - last > 4)
                {
                    if (last - start + 1 >= 30) (list ??= new()).Add((y, start, last));
                    start = -1;
                }
            }
            if (list != null) runsByRow[y] = list;
        }

        // 2. Join pieces on the same row into one line, then check there is a bottom line and red fill.
        for (int y = 0; y + FrameHeight + 1 < f.H; y++)
        {
            var row = runsByRow[y];
            if (row == null) continue;
            int i = 0;
            while (i < row.Count)
            {
                int x0 = row[i].x0, x1 = row[i].x1, topCount = row[i].x1 - row[i].x0 + 1;
                int j = i + 1;
                while (j < row.Count && row[j].x0 - x1 <= 12 && row[j].x1 - x0 < FullWidth + 20)
                {
                    topCount += row[j].x1 - row[j].x0 + 1;
                    x1 = row[j].x1;
                    j++;
                }
                i = j;
                if (topCount < MinTopRun) continue;
                // A gold line much longer than a bar is the edge of a banner or a panel ("The lava burns!"), not a bar.
                // And a bar's gold top line is one unbroken line: gold letters over red (the banner's text) leave gaps.
                if (gold)
                {
                    if (x1 - x0 + 1 > FullWidth + 20) continue;
                    int solid = 0;
                    for (int x = x0; x <= x1; x++) if (IsLine(f, cls, x, y, 2, true)) solid++;
                    if (solid * 10 < (x1 - x0 + 1) * 9) continue;
                }

                int lo = Math.Max(0, x0 - 6), hi = Math.Min(f.W - 1, Math.Max(x1 + 6, x0 + FullWidth + 16));

                // bottom line: the same frame colour, 14 px lower (13 to 15 allowed)
                int bottom = 0, by = -1;
                for (int yy = y + FrameHeight - 1; yy <= y + FrameHeight + 1 && yy < f.H; yy++)
                {
                    int count = 0;
                    for (int x = lo; x <= hi; x++)
                        if (IsLine(f, cls, x, yy, -2, gold)) count++;
                    if (count > bottom) { bottom = count; by = yy; }
                }
                if (bottom < 25) continue;

                // The bar's ends: the columns that look like a bar from top to bottom. The numbers in the middle of a bar
                // leave gaps of up to about 25 columns, so the pieces are put together into one bar until a frame side
                // comes between them, or the next piece would make the bar wider than a bar can be. Then it is the next
                // bar (two monsters side by side). Past hi, only the bar still open is finished, so it is not cut short.
                var found = new List<(int Left, int Right, int Columns)>();
                bool side = false;      // a frame side since the last piece
                for (int x = lo; x < f.W; x++)
                {
                    bool open = found.Count > 0 && !side;
                    if (x > hi && !(open && x - found[^1].Left + 1 <= FullWidth + 14)) break;
                    if (!IsBarColumn(f, cls, x, y, by, gold))
                    {
                        side |= IsSide(f, x, y, by, gold);
                        continue;
                    }
                    int start = x;
                    while (x + 1 < f.W && IsBarColumn(f, cls, x + 1, y, by, gold)) x++;
                    if (open && x - found[^1].Left + 1 <= FullWidth + 14)
                        found[^1] = (found[^1].Left, x, found[^1].Columns + x - start + 1);
                    else if (start > hi)
                        break;
                    else
                        found.Add((start, x, x - start + 1));
                    side = false;
                }

                foreach (var (left, right, columns) in found)
                {
                    if (columns < 40 || right - left + 1 < 60 || right - left + 1 > FullWidth + 14) continue;
                    if (TryBar(f, y, by, left, right, bars, gold) is Bar bar) bars.Add(bar);
                }
            }
        }
    }

    /// <summary>The bar between columns left and right (top line at row top, bottom line at row bottom), or null if there
    /// is not enough red fill in it or it is one already found.</summary>
    static Bar? TryBar(PixFrame f, int top, int bottom, int left, int right, List<Bar> bars, bool gold)
    {
        // red fill between the lines, and how far it reaches (the health left)
        int fill = 0, fx1 = left - 1;
        for (int x = left; x <= right; x++)
        {
            int inColumn = 0;
            for (int fy = top + 2; fy <= bottom - 2; fy++)
            {
                f.Get(x, fy, out int r, out int g, out int b);
                if (gold ? IsPaleFill(r, g, b) : IsFill(r, g, b)) inColumn++;
            }
            fill += inColumn;
            // (the HP numbers in a gold-framed bar can cover all but 2 or 3 rows of the fill's end)
            if (inColumn >= (gold ? 2 : 4)) fx1 = x;
        }
        if (fill < 80) return null;

        float center = (left + right) / 2f;
        // The minimap's gold frame over the red-to-black strip of the area name looks like a gold bar too (Purgatory).
        if (gold && center >= HudLeft && top < HudBottom) return null;
        // already have this bar (a thick frame line shows on two rows)?
        foreach (Bar b in bars)
            if (Math.Abs(b.TopY - top) <= 3 && Math.Abs(b.CenterX - center) <= 40) return null;

        float width = Math.Max(right - left + 1, FullWidth - 2);
        float hp = Math.Clamp((fx1 - left + 1) / width, 0f, 1f);
        int label = MeasureLabel(f, center, top, out bool warm);
        return new Bar(center, top, hp, label, warm);
    }
}
