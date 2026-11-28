namespace FluxFlow;

/// <summary>Auto-walk, the saved routes and their map, scanning markers (F10), and smart hunting.</summary>
partial class MainForm
{
    readonly RouteMap _route = new();                 // the active route's map (the walker copies it when it starts)
    readonly RouteStatsMeter _routeStats = new();
    DateTime _lastStatsTick = DateTime.UtcNow;
    bool _walkOn;                                     // V1.5's switch (not saved: Auto-walk always starts off)
    bool _walkStartedAttack;                          // Auto-walk switched Auto-attack on, so it switches it off again
    int _scans;                                       // scans running now (the page's Scan button waits for them)

    /// <summary>The route slot in use (the settings keep the slots, their names and walk settings).</summary>
    SavedRoute? ActiveSlot =>
        _settings.ActiveRoute >= 0 && _settings.ActiveRoute < _settings.Routes.Count ? _settings.Routes[_settings.ActiveRoute] : null;

    // =================================================================== auto-walk

    /// <summary>Gives the walker the walk settings (it reads them again every tick).</summary>
    void PushWalk()
    {
        _walker.PingPong = _settings.WalkMode == 1;
        _walker.DwellSeconds = _settings.WalkDwellSeconds;
        _walker.Hunt = _settings.WalkHunt;
        _walker.AttackAtStops = _settings.WalkAttack;
        _walker.SmartHunt = _settings.WalkSmartHunt;
        _walker.AvoidLava = _settings.WalkAvoidLava;
        _walker.Dash = _settings.WalkDash;
        _walker.DashKey = (Keys)_settings.WalkDashKey;
        _walker.DashEvery = _settings.WalkDashEvery;
        _walker.TurnWithMouse = _settings.WalkMouseTurn;
        _walker.KeepWeapon = _settings.WalkKeepWeapon;
        _walker.WeaponKey = (Keys)_settings.WalkWeaponKey;
        _walker.KeepSprint = _settings.WalkKeepSprint;
        _walker.SprintKey = (Keys)_settings.WalkSprintKey;
        _walker.StopBarY = _settings.WalkStopBarY;
        _walker.AimX = _settings.WalkAimX;
        _walker.ReachPx = _settings.WalkReachPx;
    }

    void ApplyWalk()
    {
        if (_walkOn)
        {
            if (!_settings.WalkHunt && _route.Route.Count == 0)
            {
                _walkOn = false;   // stays off
                SetStatus("Auto-walk needs a route (scan your markers and click them in order) or the Hunt switch.");
                return;
            }

            if (_fishOn) SetTool("fish", false);   // fishing doesn't walk
            PushWalk();
            _walker.Map = _route;
            _walker.Start();

            if (_settings.WalkAttack && !_attackOn)
            {
                _walkStartedAttack = true;
                SetTool("attack", true);
            }

            SetStatus("Auto-walk is on. Click into the Roblox window (Shift-Lock on). F6 turns it off.");
        }
        else
        {
            _walker.Stop();   // says "Auto-walk stopped" itself
            if (_walkStartedAttack)
            {
                _walkStartedAttack = false;
                SetTool("attack", false);
            }
        }
    }

    // =================================================================== route slots

    /// <summary>Copies the route map (markers, order, scan position) and the walk settings into the active route slot.</summary>
    void KeepRouteSlot()
    {
        if (ActiveSlot is not SavedRoute slot) return;
        RouteStore.Save(_route, slot);
        slot.Mode = Math.Max(0, _settings.WalkMode);
        slot.DwellSeconds = _settings.WalkDwellSeconds;
        slot.Hunt = _settings.WalkHunt;
    }

    /// <summary>Makes a route slot the one in use: its map, and its walk mode, wait and Hunt become the walk settings.</summary>
    void ShowRouteSlot(int index)
    {
        if (index < 0 || index >= _settings.Routes.Count) return;
        SavedRoute slot = _settings.Routes[index];
        RouteMap loaded = RouteStore.Load(slot);
        _route.Pins.Clear();
        _route.Pins.AddRange(loaded.Pins);
        _route.Route.Clear();
        _route.Route.AddRange(loaded.Route);
        _route.SetScanPos(loaded.LastScanPos);
        _settings.WalkMode = Math.Clamp(slot.Mode, 0, 1);
        _settings.WalkDwellSeconds = Math.Clamp(slot.DwellSeconds, 0, 600);
        _settings.WalkHunt = slot.Hunt;
        PushWalk();
    }

    void SwitchRouteSlot(int index)
    {
        if (index < 0 || index >= _settings.Routes.Count || index == _settings.ActiveRoute) return;
        bool wasWalking = _walkOn;
        if (wasWalking) SetTool("walk", false);   // a different area: never keep walking the old route
        KeepRouteSlot();
        _settings.ActiveRoute = index;
        ShowRouteSlot(index);
        SetStatus($"Route \"{_settings.Routes[index].Name}\" loaded." + (wasWalking ? " Auto-walk was stopped; press F6 to walk this route." : ""));
    }

    // =================================================================== the route map

    /// <summary>A click on a marker (V1.5's map panel): out of the route if it is in it, else it becomes the next stop.</summary>
    void ToggleStop(int pin)
    {
        if (pin < 0 || pin >= _route.Pins.Count) return;
        int at = _route.Route.IndexOf(pin);
        if (at >= 0) _route.Route.RemoveAt(at);
        else _route.Route.Add(pin);
        KeepRouteSlot();
    }

    void OrderRoute()
    {
        _route.AutoOrder(_route.LastScanPos ?? new PointF(0, 0));
        KeepRouteSlot();
    }

    void ClearRouteOrder()
    {
        _route.Route.Clear();
        KeepRouteSlot();
    }

    void ClearRouteMarkers()
    {
        if (_walkOn) SetTool("walk", false);
        _route.Pins.Clear();
        _route.Route.Clear();
        _route.ResetScan();
        KeepRouteSlot();
        SetStatus("Route markers cleared.");
    }

    async Task ScanMarkersAsync(bool countdown)
    {
        _scans++;
        PushStateSoon();
        try
        {
            if (countdown)
            {
                for (int i = 4; i >= 1; i--)
                {
                    SetStatus($"Click into your Roblox window now. Scanning the minimap in {i}...");
                    await Task.Delay(1000);
                }
            }

            SetStatus("Scanning the minimap...");
            string error = "";
            List<PointF>? offsets = await Task.Run(() => AutoWalker.CaptureMarkers(out error));
            if (_closing) return;
            if (offsets == null)
            {
                SetStatus(error);
            }
            else
            {
                RouteMap.ScanResult result = _route.AddScan(offsets, _route.LastScanPos, out int added);
                SetStatus(result switch
                {
                    RouteMap.ScanResult.NothingSeen => "No map markers are visible on the minimap here. Walk closer to your markers and try again.",
                    RouteMap.ScanResult.CannotLink => "These markers don't match the ones already scanned. Stand where at least 2 of the earlier markers are still on the minimap and scan again (or clear the markers to start over).",
                    RouteMap.ScanResult.Started => $"Map started with {added} marker(s). Walk a bit and scan again to add more, or click the dots in walking order.",
                    _ => added == 0 ? "Scan linked: no new markers here." : $"Scan linked: {added} new marker(s), {_route.Pins.Count} in total."
                });
                KeepRouteSlot();
                MarkDirty();
            }
        }
        finally
        {
            _scans--;
            PushStateSoon();
        }
    }

    // =================================================================== XP per hour of each route

    /// <summary>Every 500 ms (V1.5's RefreshWalkStatus): XP counts for the route that Auto-walk is walking right now.</summary>
    void TickRouteStats()
    {
        DateTime nowUtc = DateTime.UtcNow;
        double seconds = (nowUtc - _lastStatsTick).TotalSeconds;
        _lastStatsTick = nowUtc;
        bool counting = _walker.IsRunning && _walker.PauseReason.Length == 0 && _settings.XpCounterOn;
        _routeStats.Tick(ActiveSlot, _xp.Tracker.Get(nowUtc).Gained, seconds, counting);
    }

    void ResetRouteStats()
    {
        if (ActiveSlot is not SavedRoute slot) return;
        slot.StatXp = 0;
        slot.StatSeconds = 0;
        SetStatus($"XP per hour of \"{slot.Name}\" starts again from zero.");
    }

    // =================================================================== smart hunting

    void ApplySmartHunt()
    {
        PushWalk();
        if (_settings.WalkSmartHunt && !_settings.WalkHunt) SetStatus("Smart hunting only matters while Hunt is on.");
    }

    void ForgetSmartHunt()
    {
        _walker.Book.Clear();
        SetStatus("Smart hunting forgot what it learned and starts again.");
    }
}
