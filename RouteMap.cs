namespace FluxFlow;

/// <summary>
/// The walking route: the map markers (pins) you put on the in-game map, and the order to visit them.
///
/// The minimap is north-up with a fixed zoom, so a set of pins always looks the same, just shifted. That means the
/// player's place on our own map can be found by sliding what the minimap shows over the pins we know and taking the
/// shift where the most pins line up. No GPS, no game memory: only the pictures.
///
/// Coordinates: minimap pixels at the 2560x1440 scale, x to the east, y to the south. The first scan puts the player at
/// (0, 0). Later scans are linked to the same map through pins that both scans show.
/// </summary>
sealed class RouteMap
{
    public enum ScanResult { Started, Linked, CannotLink, NothingSeen }

    /// <summary>Where the player is on the map and how many pins agreed.</summary>
    public readonly record struct Fix(PointF Pos, int Inliers);

    const float Tolerance = 2.5f;      // two pin positions closer than this are the same pin
    const float NewPinGap = 3.5f;      // a pin this close to a known one is not a new pin
    const float HintGate = 60f;        // with a single pin we only trust a place this close to where we were

    /// <summary>All known pins (tips), on our map.</summary>
    public List<PointF> Pins { get; } = new();

    /// <summary>Where the player stood on the map at the last successful scan (null before the first one).</summary>
    public PointF? LastScanPos { get; private set; }

    /// <summary>The walking order: indexes into <see cref="Pins"/>.</summary>
    public List<int> Route { get; } = new();

    /// <summary>
    /// Finds where the player stands on the map. <paramref name="visible"/> are the pin tips the minimap shows right now,
    /// as offsets from the player. <paramref name="prior"/> is where the player was a moment ago (or null).
    /// Returns null when the pins do not give a clear answer.
    /// </summary>
    public Fix? Localize(IReadOnlyList<PointF> visible, PointF? prior)
    {
        if (visible.Count == 0 || Pins.Count == 0) return null;

        // Every (seen pin, known pin) pair proposes a player place: known - seen.
        var cands = new List<PointF>(visible.Count * Pins.Count);
        foreach (PointF v in visible)
            foreach (PointF k in Pins)
                cands.Add(new PointF(k.X - v.X, k.Y - v.Y));

        // Score each proposal by how many seen pins then land on a known pin.
        var scored = new List<(PointF pos, int n, double resid)>();
        foreach (PointF c in cands)
        {
            int n = 0;
            double sx = 0, sy = 0, resid = 0;
            foreach (PointF v in visible)
            {
                double best = double.MaxValue;
                PointF bk = default;
                foreach (PointF k in Pins)
                {
                    double d = Dist(k.X - v.X - c.X, k.Y - v.Y - c.Y);
                    if (d < best) { best = d; bk = k; }
                }
                if (best <= Tolerance)
                {
                    n++;
                    sx += bk.X - v.X;
                    sy += bk.Y - v.Y;
                    resid += best;
                }
            }
            if (n > 0) scored.Add((new PointF((float)(sx / n), (float)(sy / n)), n, resid / n));
        }
        if (scored.Count == 0) return null;

        int top = scored.Max(s => s.n);
        var leaders = scored.Where(s => s.n == top).ToList();

        // With a hint, take the leader nearest to it; without, the leaders must all agree.
        (PointF pos, int n, double resid) pick;
        if (prior.HasValue)
        {
            pick = leaders.OrderBy(s => Dist(s.pos.X - prior.Value.X, s.pos.Y - prior.Value.Y)).First();
            if (top < 2 && Dist(pick.pos.X - prior.Value.X, pick.pos.Y - prior.Value.Y) > HintGate) return null;
        }
        else
        {
            // One pin alone fits every known pin, so it can't say where we are... unless there is only one possible
            // answer (a route of a single marker, and only that marker in sight).
            if (top < 2 && leaders.Count > 1) return null;
            pick = leaders.OrderBy(s => s.resid).First();
            foreach (var l in leaders)
                if (Dist(l.pos.X - pick.pos.X, l.pos.Y - pick.pos.Y) > 6) return null;   // two different answers: do not guess
        }
        return new Fix(pick.pos, pick.n);
    }

    /// <summary>
    /// Adds what the minimap shows right now to the map. The first scan starts the map (player at 0,0); later ones must
    /// share pins with it (or have a nearby hint) so they can be placed.
    /// </summary>
    public ScanResult AddScan(IReadOnlyList<PointF> visible, PointF? prior, out int added)
    {
        added = 0;
        if (visible.Count == 0) return ScanResult.NothingSeen;
        if (Pins.Count == 0)
        {
            Pins.AddRange(visible);
            added = visible.Count;
            LastScanPos = new PointF(0, 0);
            return ScanResult.Started;
        }

        Fix? fix = Localize(visible, prior);
        if (fix == null) return ScanResult.CannotLink;

        PointF p = fix.Value.Pos;
        LastScanPos = p;
        foreach (PointF v in visible)
        {
            var world = new PointF(p.X + v.X, p.Y + v.Y);
            if (Pins.Any(k => Dist(k.X - world.X, k.Y - world.Y) <= NewPinGap)) continue;
            Pins.Add(world);
            added++;
        }
        return ScanResult.Linked;
    }

    /// <summary>A separate copy (the walker works on a copy, so editing the route while it runs can't confuse it).</summary>
    public RouteMap Clone()
    {
        var copy = new RouteMap();
        copy.Pins.AddRange(Pins);
        copy.Route.AddRange(Route);
        copy.LastScanPos = LastScanPos;
        return copy;
    }

    /// <summary>Forgets where the player stood at the last scan (used when the markers are cleared).</summary>
    public void ResetScan() => LastScanPos = null;

    /// <summary>Sets where the player stood at the last scan (used when a saved route is loaded).</summary>
    public void SetScanPos(PointF? pos) => LastScanPos = pos;

    /// <summary>Sets the route to all pins, visited nearest-first starting from <paramref name="from"/>.</summary>
    public void AutoOrder(PointF from)
    {
        Route.Clear();
        var left = Enumerable.Range(0, Pins.Count).ToList();
        PointF cur = from;
        while (left.Count > 0)
        {
            int best = left.OrderBy(i => Dist(Pins[i].X - cur.X, Pins[i].Y - cur.Y)).First();
            Route.Add(best);
            cur = Pins[best];
            left.Remove(best);
        }
    }

    static double Dist(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}
