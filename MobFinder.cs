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

    // the frame is dark orange, or a lighter orange where the scene lights it up
    static bool IsFrame(int r, int g, int b) =>
        (r >= 84 && r <= 115 && g >= 32 && g <= 52 && b <= 8) || (r >= 150 && r <= 185 && g >= 85 && g <= 115 && b <= 20);
    static bool IsFill(int r, int g, int b) => r >= 80 && g <= 20 && b <= 20;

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

    public static List<Bar> Find(PixFrame f)
    {
        var bars = new List<Bar>();
        if (f.W < 200 || f.H < 60) return bars;

        // 1. Pieces of long horizontal lines in the frame colour, per row (small gaps are bridged).
        var runsByRow = new List<(int y, int x0, int x1)>[f.H];
        for (int y = 0; y < f.H; y++)
        {
            int start = -1, last = -1;
            List<(int, int, int)>? list = null;
            for (int x = 0; x <= f.W; x++)
            {
                bool hit = false;
                if (x < f.W)
                {
                    f.Get(x, y, out int r, out int g, out int b);
                    hit = IsFrame(r, g, b);
                }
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

                int lo = Math.Max(0, x0 - 6), hi = Math.Min(f.W - 1, x0 + FullWidth + 16);

                // bottom line: the same frame colour, 14 px lower (13 to 15 allowed)
                int bottom = 0, bx0 = int.MaxValue, bx1 = -1;
                for (int by = y + FrameHeight - 1; by <= y + FrameHeight + 1 && bottom < 25; by++)
                {
                    int count = 0, mn = int.MaxValue, mx = -1;
                    for (int x = lo; x <= hi; x++)
                    {
                        f.Get(x, by, out int r, out int g, out int b);
                        if (!IsFrame(r, g, b)) continue;
                        count++;
                        if (x < mn) mn = x;
                        if (x > mx) mx = x;
                    }
                    if (count > bottom) { bottom = count; bx0 = mn; bx1 = mx; }
                }
                if (bottom < 25) continue;

                // red fill between the lines
                int fill = 0, fx0 = int.MaxValue, fx1 = -1;
                for (int fy = y + 2; fy <= y + FrameHeight - 2; fy++)
                    for (int x = lo; x <= hi; x++)
                    {
                        f.Get(x, fy, out int r, out int g, out int b);
                        if (!IsFill(r, g, b)) continue;
                        fill++;
                        if (x < fx0) fx0 = x;
                        if (x > fx1) fx1 = x;
                    }
                if (fill < 120) continue;

                int left = Math.Min(Math.Min(x0, bx0), fx0), right = Math.Max(Math.Max(x1, bx1), fx1);
                float center = (left + right) / 2f;
                // already have this bar (a thick frame line shows on two rows)?
                bool dup = false;
                foreach (Bar b in bars)
                    if (Math.Abs(b.TopY - y) <= 3 && Math.Abs(b.CenterX - center) <= 40) { dup = true; break; }
                if (dup) continue;

                float width = Math.Max(right - left + 1, FullWidth - 2);
                float hp = Math.Clamp((fx1 - left + 1) / width, 0f, 1f);
                int label = MeasureLabel(f, center, y, out bool warm);
                bars.Add(new Bar(center, y, hp, label, warm));
            }
        }
        return bars;
    }
}
