namespace FluxFlow;

/// <summary>
/// The state the page shows, built from the live settings, tools and lists. It only reads what is already there
/// (the Roblox windows come from the 2-second timer), so it is cheap enough for 4 times a second. Every decimal number
/// is made finite on the way out: JSON has no NaN or infinity, and one would stop the state from being written at all.
/// Times go out in whole seconds and rates in whole XP per hour, so an unchanged page gets no new state.
/// </summary>
partial class MainForm
{
    // The latest message of each tool since it was last switched (V1.5 showed it in the status line until the next one),
    // and its kind: "ok" or "warn".
    readonly Dictionary<string, (string Text, string Kind)> _notes = new();
    // Hotkeys another app already has, by tool: shown in that tool's status line while it is off.
    readonly Dictionary<string, string> _hotkeyProblems = new();

    UiState BuildState()
    {
        DateTime now = DateTime.UtcNow;
        XpTracker.Snapshot xp = _xp.Tracker.Get(now);
        return new UiState(
            AppInfo.Version.ToString(3),
            AppInfo.Label,
            _webhookUrl.Length > 0,
            SettingsSchema.Export(_settings),
            BuildTools(),
            new UiXp(xp.HasReading, xp.Gained, xp.LevelUps, Whole(xp.PerHour), Whole(xp.RecentPerHour), xp.Current, xp.Max,
                xp.ToNextLevel, xp.NextLevelIn is TimeSpan next && double.IsFinite(next.TotalSeconds) ? Math.Floor(next.TotalSeconds) : null,
                Math.Floor(Finite(xp.Elapsed.TotalSeconds))),
            _store.Accounts.Select(a => new UiAccount(a.UserId, a.Username, a.DisplayName, _selected.Contains(a.UserId),
                _presence.Get(a.UserId)?.Type ?? Presence.Unknown, _checks.GetValueOrDefault(a.UserId, ""))).ToList(),
            new UiLaunch(_launching, _checking),
            _windows,
            new UiWalk(Learned()),
            BuildRoute(),
            new UiUpdate(Updater.Configured, _updateChecking, _update == null ? null : AppInfo.MakeLabel(_update.Version),
                _update?.PageUrl, _installing));
    }

    /// <summary>What smart hunting learned, as V1.5's summary listed it: up to 6 types, most kills first.</summary>
    List<UiMobKind> Learned() => _walker.Book.Kinds
        .Where(k => k.Seconds >= 1)
        .OrderByDescending(k => k.Kills)
        .Take(6)
        .Select(k =>
        {
            bool known = k.Kills >= MobBook.MinKills;
            string stage = known ? "known" : k.Seconds >= MobBook.GiveUpSeconds ? "skipped" : "learning";
            double perKill = known ? k.Xp / (double)k.Kills : 0;
            double seconds = known ? k.FightSeconds / k.Kills : 0;
            return new UiMobKind(Finite(k.Width), k.Warm, k.Kills, Finite(perKill), Finite(seconds), stage);
        })
        .ToList();

    UiRoute BuildRoute() => new(
        _settings.Routes.Select(r => new UiRouteSlot(r.Name, Whole(RouteStatsMeter.PerHour(r)), Math.Round(Finite(r.StatSeconds / 3600), 2))).ToList(),
        _settings.ActiveRoute,
        _route.Pins.Select(p => new UiPoint(Finite(p.X), Finite(p.Y))).ToList(),
        _route.Route.ToList(),
        _route.LastScanPos is PointF scan ? new UiPoint(Finite(scan.X), Finite(scan.Y)) : null,
        _scans > 0);

    // =================================================================== each tool's switch and status line

    UiTools BuildTools() => new(
        Afk: AfkTool(), Fish: FishTool(), Attack: AttackTool(), Walk: WalkTool(), Xp: XpTool(), Stuck: StuckTool(),
        Report: ReportTool(), Rejoin: RejoinTool(), Saver: SaverTool(), Multi: MultiTool(), Protect: ProtectTool());

    static UiTool Ok(string status) => new(true, status, "ok");

    /// <summary>A tool that is off: "Off.", or why its hotkey doesn't work.</summary>
    UiTool OffTool(string tool) =>
        _hotkeyProblems.TryGetValue(tool, out string? problem) ? new UiTool(false, problem, "warn") : new UiTool(false, "Off.", "off");

    string? NoteText(string tool) => _notes.TryGetValue(tool, out var note) ? note.Text : null;

    UiTool AfkTool() => _afkOn
        ? Ok(NoteText("afk") ?? $"On: about every {_settings.AfkMinutes} min each Roblox window gets a key press.")
        : OffTool("afk");

    UiTool FishTool()
    {
        if (!_fishOn) return OffTool("fish");
        if (_fisher.LockedWindowClosed) return new UiTool(true, "The Roblox window Auto-fish was using has closed.", "warn");
        string pause = _fisher.PauseReason;
        if (pause.Length > 0) return new UiTool(true, "Paused: " + pause, "warn");
        return Ok(NoteText("fish") ?? "Fishing.");
    }

    UiTool AttackTool()
    {
        if (!_attackOn) return OffTool("attack");
        string pause = _clicker.PauseReason;
        if (pause.Length > 0) return new UiTool(true, "Waiting: " + pause, "warn");
        return Ok(NoteText("attack") ?? "Clicking.");
    }

    /// <summary>V1.5's walk status line (RefreshWalkStatus): its pause reason, else what it is doing (lava, hunting, stops...).</summary>
    UiTool WalkTool()
    {
        if (!_walker.IsRunning) return _walkOn ? new UiTool(true, "Starting...", "busy") : OffTool("walk");
        string pause = _walker.PauseReason;
        if (pause.Length > 0) return new UiTool(true, "Waiting: " + pause, "warn");
        string status = _walker.Status;
        return new UiTool(true, status.Length > 0 ? status : "Starting...", status is "" or "Starting..." ? "busy" : "ok");
    }

    /// <summary>V1.5's XP card: "Switched off.", else what the counter is doing ("Reading your XP." is the good one).</summary>
    UiTool XpTool()
    {
        if (!_settings.XpCounterOn) return new UiTool(false, "Switched off.", "off");
        string status = _xp.Status;
        string kind = status switch
        {
            "Reading your XP." => "ok",
            "Starting..." or "Off" => "busy",
            _ => "warn",
        };
        return new UiTool(true, status, kind);
    }

    UiTool StuckTool()
    {
        if (!_settings.StuckAlertOn) return OffTool("stuck");
        return _notes.TryGetValue("stuck", out var note) ? new UiTool(true, note.Text, note.Kind) : Ok("Watching");
    }

    UiTool ReportTool()
    {
        if (!_settings.ReportOn) return OffTool("report");
        if (_webhookUrl.Length == 0)
            return new UiTool(true, "It needs a Discord webhook address (stuck alert card above).", "warn");
        string next = _nextReportUtc == DateTime.MaxValue ? "" : $"Next one at {_nextReportUtc.ToLocalTime():HH:mm}.";
        if (!_notes.TryGetValue("report", out var note)) return Ok(next.Length > 0 ? next : "Reporting");
        return new UiTool(true, (note.Text + " " + next).Trim(), note.Kind);
    }

    UiTool RejoinTool()
    {
        if (!_settings.RejoinOn) return OffTool("rejoin");
        return _notes.TryGetValue("rejoin", out var note) ? new UiTool(true, note.Text, note.Kind) : Ok("Watching");
    }

    UiTool SaverTool()
    {
        if (!_settings.SaverOn) return OffTool("saver");
        return _notes.TryGetValue("saver", out var note) ? new UiTool(true, note.Text, note.Kind) : Ok("On.");
    }

    /// <summary>Multiple windows: on, off, or why it couldn't be switched on (V1.5's sidebar pill and status line).</summary>
    UiTool MultiTool()
    {
        bool on = _singleton.IsHolding;
        if (_notes.TryGetValue("multi", out var note)) return new UiTool(on, note.Text, on ? note.Kind : note.Kind == "warn" ? "warn" : "off");
        return on ? Ok("Multi-window on") : new UiTool(false, "Multi-window off", "off");
    }

    UiTool ProtectTool()
    {
        bool on = _loginLock.IsHolding;
        if (_notes.TryGetValue("protect", out var note)) return new UiTool(on, note.Text, on ? note.Kind : note.Kind == "warn" ? "warn" : "off");
        return new UiTool(on, on ? "On." : "Off.", on ? "ok" : "off");
    }

    // =================================================================== numbers JSON can carry

    static double Finite(double v) => double.IsFinite(v) ? v : 0;

    // Numbers that change a little every tick go out in the steps the page shows them in (whole seconds, whole XP per
    // hour), so the state only differs, and is only sent, when something visible changed.
    static double Whole(double v) => Math.Round(Finite(v));

    static float Finite(float v) => float.IsFinite(v) ? v : 0;
}
