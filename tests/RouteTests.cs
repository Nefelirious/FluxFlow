using FluxFlow;

namespace FluxFlow.Tests;

static class RouteTests
{
    static PointF P(double x, double y) => new((float)x, (float)y);

    // pin tips as offsets from the player, read from the real screenshots
    static List<PointF> Offsets(string shot)
    {
        var st = MinimapReader.Read(T.Load(shot).Crop(2245, 30, 286, 286))!;
        return st.Pins.Select(p => P(p.X - MinimapReader.Center.X, p.Y - MinimapReader.Center.Y)).ToList();
    }

    public static void Run()
    {
        var v4 = Offsets("s4"); var v6 = Offsets("s6");

        // build the map from s4 (player = origin), then find the player in s6
        var map = new RouteMap();
        var first = map.AddScan(v4, null, out int added);
        T.Check(first == RouteMap.ScanResult.Started && added == 4 && map.Pins.Count == 4, "first scan starts the map with 4 pins", first + " added " + added);
        var fix = map.Localize(v6, null);
        T.Check(fix != null, "s6: player found on the map from the pins alone (no prior)");
        if (fix != null)
        {
            // truth: between s4 and s6 the player moved by (+103, +10.5) minimap px (same pins shifted by (-103,-10.5))
            T.Near(fix.Value.Pos.X, 103.0, 1.5, "s6: player x on map");
            T.Near(fix.Value.Pos.Y, 10.5, 1.5, "s6: player y on map");
            T.Check(fix.Value.Inliers == 4, "s6: all 4 pins agree", "inliers " + fix.Value.Inliers);
        }

        // some pins hidden and a stray red thing: still found
        var partial = new List<PointF> { v6[0], v6[2], v6[3], P(-60, 90) };
        var f2 = map.Localize(partial, null);
        T.Check(f2 != null && f2.Value.Inliers == 3 && Math.Abs(f2.Value.Pos.X - 103) < 2 && Math.Abs(f2.Value.Pos.Y - 10.5) < 2, "3 good pins + 1 stray still find the player", f2 == null ? "null" : f2.Value.Pos + " in " + f2.Value.Inliers);

        // one pin only: unclear without a hint, fine with one
        T.Check(map.Localize(new List<PointF> { v6[1] }, null) == null, "one pin alone and no hint: refuses to guess");
        var f3 = map.Localize(new List<PointF> { v6[1] }, P(95, 5));
        T.Check(f3 != null && Math.Abs(f3.Value.Pos.X - 103) < 2 && Math.Abs(f3.Value.Pos.Y - 10.5) < 2, "one pin and a position hint nearby: found");
        T.Check(map.Localize(new List<PointF>(), P(95, 5)) == null, "no pins visible: no fix");

        // A route of just one marker ("stand here"): one pin seen, one pin known, so there is only one answer.
        var single = new RouteMap();
        single.Pins.Add(P(0, 0));
        var sf = single.Localize(new List<PointF> { P(-12, 7) }, null);
        T.Check(sf != null && Math.Abs(sf.Value.Pos.X - 12) < 0.01 && Math.Abs(sf.Value.Pos.Y + 7) < 0.01,
            "a map with one marker: finds the player from that marker alone", sf?.Pos.ToString() ?? "null");
        T.Check(single.Localize(new List<PointF> { P(-12, 7), P(30, 30) }, null) == null,
            "a map with one marker but two seen (another marker nearby): refuses to guess which is ours");

        // a second scan that shares 2 pins and brings 2 new ones extends the map
        var map2 = new RouteMap();
        map2.AddScan(v4, null, out _);
        var truthNew = new[] { P(300, 40), P(310, 160) };         // two new pins, positions in the map frame
        var player = P(60, 20);                                   // player stands here for the second scan
        var scan2 = new List<PointF> { P(v4[0].X - player.X, v4[0].Y - player.Y), P(v4[1].X - player.X, v4[1].Y - player.Y) };
        scan2.AddRange(truthNew.Select(t => P(t.X - player.X, t.Y - player.Y)));
        var res = map2.AddScan(scan2, null, out int add2);
        T.Check(res == RouteMap.ScanResult.Linked && add2 == 2 && map2.Pins.Count == 6, "second scan links through 2 shared pins and adds 2 new", res + " added " + add2);
        T.Check(truthNew.All(t => map2.Pins.Any(p => Math.Abs(p.X - t.X) < 2 && Math.Abs(p.Y - t.Y) < 2)), "new pins land where they should");

        // a scan that shares nothing cannot be linked
        var res3 = map2.AddScan(new List<PointF> { P(10, 10), P(80, -40) }, null, out _);
        T.Check(res3 == RouteMap.ScanResult.CannotLink, "scan with no shared pins is refused", res3.ToString());
        T.Check(new RouteMap().AddScan(new List<PointF>(), null, out _) == RouteMap.ScanResult.NothingSeen, "scan with no pins is refused");

        // auto order: 4 corners of a square starting near one corner -> walk around the square, not across
        var sq = new RouteMap();
        sq.Pins.AddRange(new[] { P(0, 0), P(100, 100), P(100, 0), P(0, 100) });
        sq.AutoOrder(P(0, 0));
        double len = 0;
        for (int i = 1; i < sq.Route.Count; i++) len += Math.Sqrt(Math.Pow(sq.Pins[sq.Route[i]].X - sq.Pins[sq.Route[i - 1]].X, 2) + Math.Pow(sq.Pins[sq.Route[i]].Y - sq.Pins[sq.Route[i - 1]].Y, 2));
        T.Check(sq.Route.Count == 4 && Math.Abs(len - 300) < 1, "auto order walks round the square (length 300)", $"order {string.Join(",", sq.Route)} length {len:0}");
    }

}
