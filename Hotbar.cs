namespace FluxFlow;

/// <summary>
/// Sees whether the weapon (hotbar slot 1) is in hand, from Everveil's hotbar at the bottom of the screen. The slot in hand
/// has a bright gold frame (about 174,150,94), the others a dim one of the same colour (about 111,96,60) (F9 pictures of
/// 28.11). After dying the weapon is put away, and Auto-walk then hit the air for hours. It only looks at pixels.
///
/// The slots' top frame edges are short gold lines (about 45 px, 73 px apart) on four rows near y 1360. How many slots
/// there are changes where they are (the bar is centred), so they are looked for. Slot 1 is the leftmost. In hand: its
/// frame at least 1.3 times as bright as the others; put away: about as bright as them; anything else: not known.
/// </summary>
static class Hotbar
{
    /// <summary>The part of the 2560x1440 window that is searched (the hotbar row).</summary>
    public static readonly Rectangle Area = new(880, 1330, 800, 70);

    public enum Hand { Unknown, InHand, NotInHand }

    const int MinRun = 30, MaxRun = 70;            // a slot's top edge is about 45 px of gold
    const int MinGap = 55, MaxGap = 95;            // from one slot to the next, about 73 px

    static bool IsGold(int r, int g, int b) => r >= 70 && g * 100 >= r * 72 && g * 100 <= r * 95 && b * 100 >= r * 38 && b * 100 <= r * 68;

    /// <summary>Is the weapon in hand, on this picture of <see cref="Area"/> (800x70 at the 1440 scale)?</summary>
    public static Hand FirstSlot(PixFrame f)
    {
        // rows that show at least two slot edges at regular gaps; the brightness of each slot's edge on them
        List<float>? starts = null;               // the slots' left ends, from the first such row
        var sums = new List<(double sum, int n)>();
        int rows = 0;
        for (int y = 0; y < f.H; y++)
        {
            var runs = new List<(int x0, int x1, double bright)>();
            int start = -1;
            double acc = 0;
            for (int x = 0; x <= f.W; x++)
            {
                bool gold = false;
                int r = 0, g = 0, b = 0;
                if (x < f.W) { f.Get(x, y, out r, out g, out b); gold = IsGold(r, g, b); }
                if (gold)
                {
                    if (start < 0) { start = x; acc = 0; }
                    acc += (r + g + b) / 3.0;
                }
                else if (start >= 0)
                {
                    int len = x - start;
                    if (len >= MinRun && len <= MaxRun) runs.Add((start, x - 1, acc / len));
                    start = -1;
                }
            }
            if (runs.Count < 2) continue;
            bool regular = true;
            for (int i = 1; i < runs.Count; i++)
            {
                int gap = runs[i].x0 - runs[i - 1].x0;
                if (gap < MinGap || gap > MaxGap) { regular = false; break; }
            }
            if (!regular) continue;
            if (starts == null)
            {
                starts = runs.Select(r => (float)r.x0).ToList();
                foreach (var _ in runs) sums.Add((0, 0));
            }
            // line this row's runs up with the slots found first (a pixel or two either way)
            foreach (var run in runs)
            {
                int slot = starts.FindIndex(sx => Math.Abs(sx - run.x0) <= 8);
                if (slot < 0) continue;
                sums[slot] = (sums[slot].sum + run.bright, sums[slot].n + 1);
            }
            rows++;
        }
        if (starts == null || rows < 2 || sums.Count < 2 || sums.Any(s => s.n == 0)) return Hand.Unknown;

        double first = sums[0].sum / sums[0].n;
        var others = sums.Skip(1).Select(s => s.sum / s.n).OrderBy(v => v).ToList();
        double median = others[others.Count / 2];
        if (median <= 0) return Hand.Unknown;
        double ratio = first / median;
        if (ratio >= 1.3) return Hand.InHand;
        if (ratio >= 0.85 && ratio <= 1.12) return Hand.NotInHand;
        return Hand.Unknown;
    }

    /// <summary>The part of a window this big that holds <see cref="Area"/>, in the window's own pixels.</summary>
    public static Rectangle AreaIn(Size window)
    {
        double s = window.Height / 1440.0;
        int x = (int)Math.Round(window.Width / 2.0 + (Area.X - 1280) * s);   // centred on the window
        return new Rectangle(x, (int)Math.Round(Area.Y * s), (int)Math.Round(Area.Width * s), (int)Math.Round(Area.Height * s));
    }

    /// <summary>A grab of <see cref="AreaIn"/> at the 1440 scale (a pixel or two off is only cropped, not resized).</summary>
    public static PixFrame ToRef(PixFrame shot)
    {
        if (Math.Abs(shot.W - Area.Width) <= Area.Width / 100 && Math.Abs(shot.H - Area.Height) <= 2)
            return shot.Crop(0, 0, Math.Min(Area.Width, shot.W), Math.Min(Area.Height, shot.H));
        return shot.Resize(Area.Width, Area.Height);
    }
}
