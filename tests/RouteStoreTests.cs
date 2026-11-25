using FluxFlow;

namespace FluxFlow.Tests;

static class RouteStoreTests
{
    public static void Run()
    {
        // An old settings file (one route) becomes 3 route slots, the old route in the first one.
        var slots = RouteStore.Migrate(new List<SavedRoute>(), new List<float> { 1, 2, 3, 4, 5, 6 }, new List<int> { 2, 0 },
            mode: 1, dwell: 7, hunt: true);
        T.Check(slots.Count == RouteStore.SlotCount, "old settings: 3 route slots made", slots.Count.ToString());
        T.Check(slots[0].Pins.SequenceEqual(new float[] { 1, 2, 3, 4, 5, 6 }) && slots[0].Order.SequenceEqual(new[] { 2, 0 }),
            "old route kept in slot 1");
        T.Check(slots[0].Mode == 1 && slots[0].DwellSeconds == 7 && slots[0].Hunt, "old walk settings kept in slot 1");
        T.Check(slots[1].Pins.Count == 0 && slots[2].Pins.Count == 0, "other slots start empty");
        T.Check(slots.Select(s => s.Name).SequenceEqual(new[] { "Route 1", "Route 2", "Route 3" }), "default names");

        // Already new settings: kept as they are (only padded to 3 slots, never more than 3).
        var have = new List<SavedRoute> { new() { Name = "Purgatory", Pins = { 9, 9 } } };
        var again = RouteStore.Migrate(have, new List<float> { 1, 2 }, new List<int> { 0 }, 0, 3, false);
        T.Check(again.Count == 3 && again[0].Name == "Purgatory" && again[0].Pins.SequenceEqual(new float[] { 9, 9 }),
            "new settings are not overwritten by the old single route");

        // Route map <-> saved slot keeps markers, order and the last scan position.
        var map = new RouteMap();
        map.Pins.AddRange(new[] { new PointF(1, 2), new PointF(30, -4), new PointF(-7, 8) });
        map.Route.AddRange(new[] { 2, 0, 1 });
        map.SetScanPos(new PointF(5, 6));
        var saved = new SavedRoute { Name = "Area 2" };
        RouteStore.Save(map, saved);
        var back = RouteStore.Load(saved);
        T.Check(back.Pins.SequenceEqual(map.Pins) && back.Route.SequenceEqual(map.Route) && back.LastScanPos == new PointF(5, 6),
            "a route survives saving and loading");

        // XP per hour per route: only counted while walking that route, and never minus.
        var purg = new SavedRoute { Name = "Purgatory" };
        var meter = new RouteStatsMeter();
        meter.Tick(purg, 1000, 0.5, counting: true);              // first look: just remembers the number
        for (int i = 1; i <= 7200; i++) meter.Tick(purg, 1000 + i * 25, 0.5, counting: true);   // 1 h at 50 XP/s
        T.Near(RouteStatsMeter.PerHour(purg), 180_000, 1, "an hour at 50 XP/s on a route: 180,000 XP/h");
        T.Near(purg.StatSeconds, 3600, 0.01, "walking time counted");
        long before = purg.StatXp;
        meter.Tick(purg, 1000 + 7200 * 25 + 5000, 0.5, counting: false);   // XP while not walking (paused, other window)
        T.Check(purg.StatXp == before, "XP while not walking is not counted for the route");
        meter.Tick(purg, 0, 0.5, counting: true);                         // the XP counter was reset
        meter.Tick(purg, 100, 0.5, counting: true);
        T.Check(purg.StatXp == before + 100, "a reset of the XP counter doesn't subtract", (purg.StatXp - before).ToString());
        var fresh = new SavedRoute();
        meter.Tick(fresh, 100, 30, counting: true);
        meter.Tick(fresh, 900, 30, counting: true);
        T.Check(RouteStatsMeter.PerHour(fresh) == 0, "no XP/h before 2 minutes of walking");

        // Broken data in a settings file is cleaned up instead of crashing the walker.
        var broken = new SavedRoute { Pins = { 1, 2, 3 }, Order = { 0, 5, -1, 0 } };
        var fixedMap = RouteStore.Load(broken);
        T.Check(fixedMap.Pins.Count == 1 && fixedMap.Route.SequenceEqual(new[] { 0 }), "bad marker numbers are dropped",
            $"{fixedMap.Pins.Count} pins, order {string.Join(",", fixedMap.Route)}");
    }
}
