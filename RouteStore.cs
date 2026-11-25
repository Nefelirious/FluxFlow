namespace FluxFlow;

/// <summary>
/// One saved walking route ("route slot"), as it is kept in the settings file: the map markers, the walking order and
/// the walk settings that belong to that area (for example Hunt on in Purgatory, off where monsters come to you).
/// </summary>
sealed class SavedRoute
{
    public string Name { get; set; } = "";
    public List<float> Pins { get; set; } = new();   // x0, y0, x1, y1, ... in minimap pixels (the route's own frame)
    public List<int> Order { get; set; } = new();    // marker numbers in walking order
    public float? ScanX { get; set; }                // where you stood at the last scan
    public float? ScanY { get; set; }
    public int Mode { get; set; }                    // 0 = loop, 1 = back and forth
    public int DwellSeconds { get; set; } = 3;
    public bool Hunt { get; set; }
    public long StatXp { get; set; }        // XP gained while Auto-walk walked this route (all sessions)
    public double StatSeconds { get; set; } // how long Auto-walk walked this route
}

/// <summary>
/// Measures XP per hour for each saved route, so you can see which area is really best. XP only counts while Auto-walk
/// is walking that route (and not waiting); a reset of the XP counter never subtracts.
/// </summary>
sealed class RouteStatsMeter
{
    long _lastGained = -1;

    /// <param name="slot">The route in use (null = none).</param>
    /// <param name="gainedNow">The XP counter's "gained this session" right now.</param>
    /// <param name="seconds">Time since the last call.</param>
    /// <param name="counting">Auto-walk is walking this route right now.</param>
    public void Tick(SavedRoute? slot, long gainedNow, double seconds, bool counting)
    {
        if (_lastGained < 0 || gainedNow < _lastGained)
        {
            _lastGained = gainedNow;   // first look, or the counter was reset
            return;
        }
        long delta = gainedNow - _lastGained;
        _lastGained = gainedNow;
        if (!counting || slot == null) return;
        slot.StatXp += delta;
        slot.StatSeconds += seconds;
    }

    /// <summary>XP per hour on that route (0 until it was walked for 2 minutes).</summary>
    public static double PerHour(SavedRoute s) => s.StatSeconds >= 120 ? s.StatXp / (s.StatSeconds / 3600) : 0;
}

/// <summary>Turns saved route slots into route maps and back, and upgrades settings from before route slots existed.</summary>
static class RouteStore
{
    public const int SlotCount = 3;

    /// <summary>
    /// The route slots to use. Old settings files (V1.3) had one route in RoutePins/RouteOrder: it becomes slot 1.
    /// Always returns exactly <see cref="SlotCount"/> slots.
    /// </summary>
    public static List<SavedRoute> Migrate(List<SavedRoute>? slots, List<float>? oldPins, List<int>? oldOrder, int mode, int dwell, bool hunt)
    {
        var result = (slots ?? new()).Take(SlotCount).ToList();
        if (result.Count == 0)
        {
            result.Add(new SavedRoute
            {
                Pins = oldPins?.ToList() ?? new(),
                Order = oldOrder?.ToList() ?? new(),
                Mode = mode,
                DwellSeconds = dwell,
                Hunt = hunt
            });
        }
        while (result.Count < SlotCount) result.Add(new SavedRoute());
        for (int i = 0; i < result.Count; i++)
            if (string.IsNullOrWhiteSpace(result[i].Name)) result[i].Name = $"Route {i + 1}";
        return result;
    }

    /// <summary>Makes a route map from a saved slot. Broken entries (a marker number that doesn't exist) are dropped.</summary>
    public static RouteMap Load(SavedRoute slot)
    {
        var map = new RouteMap();
        for (int i = 0; i + 1 < slot.Pins.Count; i += 2) map.Pins.Add(new PointF(slot.Pins[i], slot.Pins[i + 1]));
        foreach (int index in slot.Order)
            if (index >= 0 && index < map.Pins.Count && !map.Route.Contains(index)) map.Route.Add(index);
        map.SetScanPos(slot.ScanX is float x && slot.ScanY is float y ? new PointF(x, y) : null);
        return map;
    }

    /// <summary>Writes a route map into a saved slot (the name and walk settings are left as they are).</summary>
    public static void Save(RouteMap map, SavedRoute slot)
    {
        slot.Pins = map.Pins.SelectMany(p => new[] { p.X, p.Y }).ToList();
        slot.Order = map.Route.ToList();
        slot.ScanX = map.LastScanPos?.X;
        slot.ScanY = map.LastScanPos?.Y;
    }
}
