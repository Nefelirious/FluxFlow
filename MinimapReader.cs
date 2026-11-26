namespace FluxFlow;

/// <summary>
/// Reads Everveil's minimap (top right corner of the window) from a picture of it. It only looks at pixels.
///
/// What the minimap is like (measured from real screenshots at 2560x1440):
///  - It is always centred on the player and always north-up, at a fixed zoom. So the world moves under the
///    player marker, and the same set of map markers always looks the same, just shifted.
///  - The player is a small arrow made of a flat red triangle with a gold edge. The arrow turns to show which way
///    the character faces (needs Shift-Lock, see the Grind page).
///  - The markers you put on the map are pins: a flat red dot (exactly the same red as the arrow) inside a gold ring,
///    with a small point below it.
///
/// How the reading works:
///  1. Mark every pixel that has the exact "marker red". Group touching pixels into blobs.
///  2. The blob closest to the picture centre with an arrow-like size is the arrow. The other blobs that are round,
///     the right size and have a gold ring are pins. (The corner jewels of the frame and the Warden's Gate diamond
///     are not round dots of that size, or sit at the border, so they are skipped.)
///  3. Heading: the arrow's pivot (the exact spot of the player) is the centre of the minimap, about 3.9 px ahead of the
///     red triangle's middle. So the direction from the triangle's middle to the centre already gives the heading.
///     That is refined by rotating the real triangle shape (taken from a screenshot) over the red blob and taking the
///     angle that fits best, but only near the first guess, because a small triangle looks almost the same every 120 degrees.
/// </summary>
static class MinimapReader
{
    public const int RefWidth = 2560;
    public const int RefHeight = 1440;

    /// <summary>Where the minimap sits in a 2560x1440 window: x, y, width, height (measured from its frame jewels).</summary>
    public static readonly Rectangle RoiRef = new(2245, 30, 286, 286);

    /// <summary>The player (the middle of the minimap) inside the cut-out picture, at the 2560x1440 scale.</summary>
    public static readonly PointF Center = new(142.5f, 142.0f);

    /// <summary>The point of a pin is this far below the middle of its red dot.</summary>
    public const float PinTipDy = 11.5f;

    const int RedR = 176, RedG = 44, RedB = 58, RedTol = 10;
    const float ArrowAhead = 3.9f;   // the pivot is this far ahead of the red triangle's middle

    // Outline of the red arrow triangle with the arrow pointing up, relative to the middle of its red pixels.
    static readonly PointF[] ArrowShape =
    {
        new(-1.4f, -5.01f), new(0.6f, -5.01f), new(2.6f, -2.01f), new(4.6f, 1.99f),
        new(4.6f, 2.99f), new(-4.4f, 2.99f), new(-4.4f, 1.99f), new(-2.4f, -3.01f),
    };

    /// <summary>The part of a window (of any size) that holds the minimap, in window pixels. Anchored to the top right.</summary>
    public static Rectangle ClientRoi(Size client)
    {
        double s = client.Height / (double)RefHeight;
        int size = (int)Math.Round(RoiRef.Width * s, MidpointRounding.AwayFromZero);
        int x = (int)Math.Round(client.Width - (RefWidth - RoiRef.X) * s, MidpointRounding.AwayFromZero);
        int y = (int)Math.Round(RoiRef.Y * s, MidpointRounding.AwayFromZero);
        return new Rectangle(x, y, size, size);
    }

    public sealed class State
    {
        /// <summary>Which way the character faces: 0 = north (up on the map), 90 = east, 180 = south, 270 = west.</summary>
        public double HeadingDeg;
        /// <summary>Tips of the map pins, in the picture's pixels (2560x1440 scale).</summary>
        public List<PointF> Pins = new();
        public PointF ArrowCentroid;
        /// <summary>How far the shape-fit heading is from the centre-based guess (small = trustworthy).</summary>
        public double AgreementDeg;
    }

    sealed class Blob
    {
        public int Area, X0, Y0, X1, Y1;
        public double Cx, Cy;
        public List<(int x, int y)> Pts = new();
        public int W => X1 - X0 + 1;
        public int H => Y1 - Y0 + 1;
    }

    /// <summary>
    /// Reads the minimap picture (already at the 2560x1440 scale, exactly <see cref="RoiRef"/> in size).
    /// <paramref name="center"/> overrides where the player is (used by tests); normally it is <see cref="Center"/>.
    /// Returns null when no player arrow is found.
    /// </summary>
    public static State? Read(PixFrame mm, PointF? center = null)
    {
        PointF c = center ?? Center;
        List<Blob> blobs = FindRedBlobs(mm);

        Blob? arrow = null;
        double best = 7.5;
        foreach (Blob b in blobs)
        {
            if (b.Area < 25 || b.Area > 60) continue;
            double d = Dist(b.Cx - c.X, b.Cy - c.Y);
            if (d < best) { best = d; arrow = b; }
        }
        if (arrow == null) return null;

        // First guess of the heading: from the red triangle's middle towards the player's pivot (the centre).
        double vx = c.X - arrow.Cx, vy = c.Y - arrow.Cy;
        double len = Dist(vx, vy);
        if (len < 1.8 || len > 6.5) return null;   // the arrow is not where the player should be: wrong place or window size
        double geo = Norm(Math.Atan2(vx, -vy) * 180 / Math.PI);

        // Refine with the real triangle shape, only near the first guess.
        double fit = BestShapeAngle(arrow, geo, 45);
        double heading = Math.Abs(AngDiff(fit, geo)) <= 40 ? fit : geo;

        var state = new State { HeadingDeg = Norm(heading), ArrowCentroid = new PointF((float)arrow.Cx, (float)arrow.Cy), AgreementDeg = Math.Abs(AngDiff(fit, geo)) };
        foreach (Blob b in blobs)
        {
            if (b == arrow) continue;
            if (!LooksLikePin(mm, b)) continue;
            state.Pins.Add(new PointF((float)b.Cx, (float)b.Cy + PinTipDy));
        }
        return state;
    }

    static bool LooksLikePin(PixFrame mm, Blob b)
    {
        if (b.Area < 14 || b.Area > 55 || b.W > 10 || b.H > 10 || b.W < 3 || b.H < 3) return false;
        if ((double)b.Area / (b.W * b.H) < 0.58) return false;                       // a round dot, not a triangle or a bar
        if (b.X0 < 6 || b.Y0 < 6 || b.X1 > mm.W - 7 || b.Y1 > mm.H - 7) return false; // frame jewels and cut-off things at the border

        // A pin's dot sits inside a gold ring.
        int gold = 0;
        int cx = (int)Math.Round(b.Cx), cy = (int)Math.Round(b.Cy);
        for (int y = cy - 8; y <= cy + 8; y++)
        {
            if (y < 0 || y >= mm.H) continue;
            for (int x = cx - 8; x <= cx + 8; x++)
            {
                if (x < 0 || x >= mm.W) continue;
                double d = Dist(x - b.Cx, y - b.Cy);
                if (d < 4.5 || d > 7.8) continue;
                mm.Get(x, y, out int r, out int g, out int bl);
                if (r >= 170 && g >= 100 && g <= 215 && bl <= 125 && r - bl >= 70) gold++;
            }
        }
        return gold >= 50;
    }

    static List<Blob> FindRedBlobs(PixFrame mm)
    {
        int w = mm.W, h = mm.H;
        var mask = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                mm.Get(x, y, out int r, out int g, out int b);
                mask[y * w + x] = Math.Abs(r - RedR) <= RedTol && Math.Abs(g - RedG) <= RedTol && Math.Abs(b - RedB) <= RedTol;
            }

        var blobs = new List<Blob>();
        var stack = new Stack<int>();
        for (int start = 0; start < mask.Length; start++)
        {
            if (!mask[start]) continue;
            var blob = new Blob { X0 = int.MaxValue, Y0 = int.MaxValue, X1 = -1, Y1 = -1 };
            mask[start] = false;
            stack.Push(start);
            double sx = 0, sy = 0;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int x = i % w, y = i / w;
                blob.Pts.Add((x, y));
                sx += x; sy += y;
                if (x < blob.X0) blob.X0 = x;
                if (x > blob.X1) blob.X1 = x;
                if (y < blob.Y0) blob.Y0 = y;
                if (y > blob.Y1) blob.Y1 = y;
                if (x > 0 && mask[i - 1]) { mask[i - 1] = false; stack.Push(i - 1); }
                if (x < w - 1 && mask[i + 1]) { mask[i + 1] = false; stack.Push(i + 1); }
                if (y > 0 && mask[i - w]) { mask[i - w] = false; stack.Push(i - w); }
                if (y < h - 1 && mask[i + w]) { mask[i + w] = false; stack.Push(i + w); }
            }
            blob.Area = blob.Pts.Count;
            if (blob.Area < 8 || blob.Area > 400) continue;
            blob.Cx = sx / blob.Area;
            blob.Cy = sy / blob.Area;
            blobs.Add(blob);
        }
        return blobs;
    }

    /// <summary>Angle (within +-window of the guess) at which the arrow shape covers the blob best.</summary>
    static double BestShapeAngle(Blob arrow, double guess, int window)
    {
        int ox = (int)Math.Round(arrow.Cx), oy = (int)Math.Round(arrow.Cy);
        const int R = 9;
        int n = 2 * R + 1;
        var observed = new bool[n * n];
        foreach (var (x, y) in arrow.Pts)
        {
            int gx = x - (ox - R), gy = y - (oy - R);
            if (gx >= 0 && gx < n && gy >= 0 && gy < n) observed[gy * n + gx] = true;
        }

        // orientation of the outline (so the inside test works for either winding)
        double area2 = 0;
        for (int i = 0; i < ArrowShape.Length; i++)
        {
            PointF a = ArrowShape[i], b = ArrowShape[(i + 1) % ArrowShape.Length];
            area2 += a.X * b.Y - b.X * a.Y;
        }
        double sign = area2 >= 0 ? 1 : -1;

        double bestCost = double.MaxValue, bestAngle = guess;
        var poly = new PointF[ArrowShape.Length];
        for (int step = -window; step <= window; step++)
        {
            double ang = guess + step;
            double rad = ang * Math.PI / 180, cs = Math.Cos(rad), sn = Math.Sin(rad);
            for (int i = 0; i < poly.Length; i++)
                poly[i] = new PointF((float)(arrow.Cx + ArrowShape[i].X * cs - ArrowShape[i].Y * sn),
                                     (float)(arrow.Cy + ArrowShape[i].X * sn + ArrowShape[i].Y * cs));

            double cost = 0;
            for (int gy = 0; gy < n; gy++)
                for (int gx = 0; gx < n; gx++)
                {
                    int cover = 0;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                            if (Inside(poly, sign, ox - R + gx + (sx - 1) / 3.0, oy - R + gy + (sy - 1) / 3.0)) cover++;
                    cost += Math.Abs(cover / 9.0 - (observed[gy * n + gx] ? 1 : 0));
                }
            if (cost < bestCost) { bestCost = cost; bestAngle = ang; }
        }
        return Norm(bestAngle);
    }

    static bool Inside(PointF[] poly, double sign, double x, double y)
    {
        for (int i = 0; i < poly.Length; i++)
        {
            PointF a = poly[i], b = poly[(i + 1) % poly.Length];
            double cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
            if (cross * sign < -1e-9) return false;
        }
        return true;
    }

    static double Dist(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
    static double Norm(double deg) { deg %= 360; return deg < 0 ? deg + 360 : deg; }
    static double AngDiff(double a, double b) { double d = (a - b) % 360; if (d > 180) d -= 360; if (d < -180) d += 360; return d; }
}
