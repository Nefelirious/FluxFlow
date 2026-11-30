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
    const int MaxOffCentre = 20;                   // the bar is centred on the window (and so on Area)

    static bool IsGold(int r, int g, int b) => r >= 70 && g * 100 >= r * 72 && g * 100 <= r * 95 && b * 100 >= r * 38 && b * 100 <= r * 68;

    /// <summary>Is the weapon in hand, on this picture of <see cref="Area"/> (800x70 at the 1440 scale)?</summary>
    public static Hand FirstSlot(PixFrame f) => FirstSlot(f, out _, out _);

    /// <summary>As <see cref="FirstSlot(PixFrame)"/>, also giving how many slots it found and slot 1's frame brightness
    /// next to the others' (0 when not found), for the F9 text.</summary>
    public static Hand FirstSlot(PixFrame f, out int slots, out double ratio)
    {
        slots = 0;
        ratio = 0;
        // Rows that show at least two slot edges at regular gaps, centred like the bar. Sand is gold-coloured too, so a
        // row of sand can look like two slot edges (30.11, The Burning Sands): the rows are put in groups that have
        // their edges in the same places, and the group seen on the most rows is the hotbar.
        var groups = new List<(List<int> starts, List<List<double>> bright)>();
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
            double centre = (runs[0].x0 + runs[^1].x1) / 2.0;
            if (Math.Abs(centre - f.W / 2.0) > MaxOffCentre) continue;
            // the same slots as a group found before (a pixel or two either way), or a new group
            int gi = groups.FindIndex(g => g.starts.Count == runs.Count && g.starts.Zip(runs, (sx, r) => Math.Abs(sx - r.x0) <= 8).All(ok => ok));
            if (gi < 0) { groups.Add((runs.Select(r => r.x0).ToList(), new List<List<double>>())); gi = groups.Count - 1; }
            groups[gi].bright.Add(runs.Select(r => r.bright).ToList());
        }
        if (groups.Count == 0) return Hand.Unknown;
        var best = groups.OrderByDescending(g => g.bright.Count).First();
        if (best.bright.Count < 2 || best.starts.Count < 2) return Hand.Unknown;

        slots = best.starts.Count;
        var means = Enumerable.Range(0, slots).Select(i => best.bright.Average(row => row[i])).ToList();
        double first = means[0];
        var others = means.Skip(1).OrderBy(v => v).ToList();
        double median = others[others.Count / 2];
        if (median <= 0) return Hand.Unknown;
        ratio = first / median;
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
