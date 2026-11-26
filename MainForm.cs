using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// FluxFlow's main window. Since V2 it is a thin host around one web page (WebViewHost, MainForm.Ui.cs) plus the parts
/// that need a real window: the tray icon, the hotkeys, the timers that drive the tools, and saving on close.
/// The tools' logic sits in the area files, as it was in V1.5's MainForm: MainForm.Accounts.cs, .Tools.cs, .Walk.cs,
/// .Alerts.cs and .System.cs. What the page shows is built in MainForm.State.cs.
/// </summary>
sealed partial class MainForm : Form
{
    // ---- services (the working parts, unchanged) -----------------------------------------------------------
    readonly AccountStore _store = new();
    readonly Settings _settings = Settings.Load();
    readonly SingletonGuard _singleton = new();
    readonly LoginFileLock _loginLock = new();
    readonly AntiAfk _afk = new();
    readonly AutoFisher _fisher = new();
    readonly AutoClicker _clicker = new();
    readonly Alerter _alerter = new();
    readonly StuckWatchdog _watchdog;
    readonly XpMeter _xp = new();
    readonly AutoWalker _walker = new();
    readonly BackgroundSaver _saver = new();
    readonly RejoinBrain _rejoin = new();
    readonly PresenceTracker _presence = new();
    readonly RobloxLogWatcher _robloxLogs = new(RobloxLogWatcher.DefaultFolder);

    // ---- timers (V1.5's; the window's label timers became the state timer) ----------------------------------
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };            // running windows, keep awake, tray text
    readonly System.Windows.Forms.Timer _afkTimer = new() { Interval = 5000 };
    readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 5000 };
    readonly System.Windows.Forms.Timer _walkTimer = new() { Interval = 500 };         // XP per hour of each route
    readonly System.Windows.Forms.Timer _saverTimer = new() { Interval = 2000 };
    readonly System.Windows.Forms.Timer _presenceTimer = new() { Interval = 60_000 };
    readonly System.Windows.Forms.Timer _rejoinTimer = new() { Interval = 5000 };
    readonly System.Windows.Forms.Timer _reportTimer = new() { Interval = 30_000 };
    readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 12 * 60 * 60 * 1000 };
    readonly System.Windows.Forms.Timer _stateTimer = new() { Interval = 250 };        // the page's state, at most 4 a second
    readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 2000 };        // the settings file, 2 s after the last change

    readonly NotifyIcon _tray = new();
    readonly WebViewHost _host;
    bool _trayTipShown;
    bool _closing;

    public MainForm()
    {
        Text = $"FluxFlow {AppInfo.Label}";
        if (Theme.AppIcon != null) Icon = Theme.AppIcon;
        AutoScaleMode = AutoScaleMode.None;   // the page scales itself; the window's size follows Windows' scaling below
        bool dark = IsDarkTheme();
        BackColor = dark ? DarkBackground : LightBackground;
        // The page is made for at least 880x640 (CSS pixels) inside the window, and opens at 1000x700.
        ClientSize = new Size(Px(1000), Px(700));
        MinimumSize = SizeFromClientSize(new Size(Px(880), Px(640)));
        StartPosition = FormStartPosition.CenterScreen;

        _watchdog = new StuckWatchdog(_fisher, _clicker, _alerter) { Walker = _walker };
        _clicker.Gate = () => !_walker.IsRunning || _walker.AttackGateOpen;   // while walking, click only when a monster is in reach
        _walker.Map = _route;

        // The page, with its own browser profile (never the login window's, so it can't see Roblox cookies).
        _host = new WebViewHost(this, Path.Combine(AppPaths.DataDir, "ui-web")) { InitialTheme = dark ? "dark" : "light" };
        _host.PageReady += OnPageReady;
        _host.Message += OnPageMessage;
        _host.Failed += OnPageFailed;

        BuildActions();   // in DEBUG this throws when an action the page can send has no handler
        LoadSettings();
        WireEvents();
        BuildTray();
    }

    // =================================================================== start-up

    /// <summary>
    /// Puts the saved settings into the tools, as V1.5's LoadSettingsIntoControls did (including its limits: a hand-edited
    /// settings file can't push a value out of range).
    /// </summary>
    void LoadSettings()
    {
        Settings s = _settings;
        s.Normalize();
        s.DelaySeconds = Math.Clamp(s.DelaySeconds, 3, 120);
        s.AfkMinutes = Math.Clamp(s.AfkMinutes, 1, 15);
        s.AfkAction = Math.Clamp(s.AfkAction, 0, 2);
        s.FishLeadMs = Math.Clamp(s.FishLeadMs, 0, 250);
        s.FishReelKey = Math.Clamp(s.FishReelKey, 0, 1);
        s.FishCastKey = Math.Clamp(s.FishCastKey, 0, 1);
        s.ReportMinutes = Math.Clamp(s.ReportMinutes / 15 * 15, 15, 240);
        s.AttackClicksPerSecond = Math.Clamp(s.AttackClicksPerSecond, 1, 20);
        s.WalkMode = Math.Clamp(s.WalkMode, 0, 1);
        s.WalkDwellSeconds = Math.Clamp(s.WalkDwellSeconds, 0, 600);
        s.WalkStopBarY = Math.Clamp(s.WalkStopBarY, 450, 760);
        s.WalkAimX = Math.Clamp(s.WalkAimX, 1000, 1400);
        s.WalkReachPx = Math.Clamp(s.WalkReachPx, 1, 20);
        s.StuckMinutes = Math.Clamp(s.StuckMinutes, 1, 60);
        s.StuckNoXpMinutes = Math.Clamp(s.StuckNoXpMinutes, 2, 120);
        s.SaverLevel = Math.Clamp(s.SaverLevel, 0, 1);
        s.Theme = Math.Clamp(s.Theme, 0, 2);
        if (s.Skills.Count > Settings.SkillSlotCount) s.Skills.RemoveRange(Settings.SkillSlotCount, s.Skills.Count - Settings.SkillSlotCount);
        foreach (SkillSlot skill in s.Skills) skill.CooldownSeconds = Math.Clamp(skill.CooldownSeconds, 1, 600);

        _afk.Interval = TimeSpan.FromMinutes(s.AfkMinutes);
        _afk.CustomKey = (Keys)s.AfkKey;
        _afk.Action = (AfkAction)s.AfkAction;

        _fisher.LeadMs = s.FishLeadMs;
        _fisher.ReelWithE = s.FishReelKey == 1;
        _fisher.CastWithE = s.FishCastKey == 1;

        _clicker.ClicksPerSecond = s.AttackClicksPerSecond;
        PushSkills();

        _walker.Book = new MobBook(s.MobBook);
        _walker.XpGained = () => _xp.IsRunning ? _xp.Tracker.Get(DateTime.UtcNow).Gained : null;
        ShowRouteSlot(s.ActiveRoute);   // the active route and its walk settings (also gives the walker its settings)

        _watchdog.NoXpOn = s.StuckNoXpOn;
        _watchdog.NoXpMinutes = s.StuckNoXpMinutes;
        _watchdog.Xp = () => _xp.IsRunning ? _xp.Tracker.Get(DateTime.UtcNow) : null;
        _watchdog.Minutes = s.StuckMinutes;
        _webhookUrl = s.GetWebhook().Trim();
        _alerter.Beep = s.AlertBeep;
        _alerter.WebhookUrl = _webhookUrl;
        _alerter.PingUserId = s.AlertPingUserId.Trim();

        _saver.Level = (SaverLevel)s.SaverLevel;
    }

    /// <summary>The timers and the tools' messages, and what happens when the window is shown and closed.</summary>
    void WireEvents()
    {
        _timer.Tick += (_, _) => RefreshRunning();
        _afkTimer.Tick += async (_, _) => await _afk.TickAsync();
        _walkTimer.Tick += (_, _) => TickRouteStats();
        _watchTimer.Tick += (_, _) => _watchdog.Tick();
        _saverTimer.Tick += (_, _) => _saver.Tick();
        _rejoinTimer.Tick += async (_, _) => await RejoinTickAsync();
        _presenceTimer.Tick += async (_, _) => await RefreshPresenceAsync();
        _updateTimer.Tick += async (_, _) => { if (_settings.CheckUpdates) await CheckForUpdateAsync(manual: false); };
        _reportTimer.Tick += async (_, _) => await ReportTickAsync();
        _stateTimer.Tick += (_, _) => PushState();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveSettings(); };

        // Each tool's messages: a toast, and the latest one stays in that tool's status line. Fish, attack and walk
        // raise them on their own threads; ToolLog moves them over to the window's thread.
        _afk.Log += message => ToolLog("afk", message);
        _fisher.Log += message => ToolLog("fish", message);
        _clicker.Log += message => ToolLog("attack", message);
        _walker.Log += message => ToolLog("walk", message);
        _saver.Log += message => ToolLog("saver", message, message.Contains("couldn't be changed") ? "warn" : "ok");
        _watchdog.Log += message => ToolLog("stuck", message, message.StartsWith("Stuck alert: everything", StringComparison.Ordinal) ? "ok" : "warn");
        _watchdog.ResolveAccount = AccountNameForPid;
        _watchdog.Screenshot = pid => _settings.AlertScreenshot ? GameShot.Capture(pid) : null;

        // Saves a rotated cookie as soon as Roblox hands one out.
        RobloxApi.CookieRotated += _ => { try { _store.Save(); } catch { /* retried on next change */ } };

        Load += async (_, _) => await StartPageAsync();
        Shown += (_, _) => OnFirstShown();
        Activated += (_, _) => OnWindowActivated();   // back from the game or the tray: what was said meanwhile shows again
        FormClosing += (_, _) => OnClosing();
        FormClosed += (_, _) => _host.Dispose();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsSettingChanged;
    }

    /// <summary>Starts the page. If its browser can't start, the tools still work from the tray and the hotkeys.</summary>
    async Task StartPageAsync()
    {
        try
        {
            await _host.StartAsync(BackColor);
        }
        catch (Exception ex)
        {
            _pageFailed = true;
            MessageBox.Show(this,
                $"FluxFlow's window couldn't start its browser ({ex.Message}).\n\n" +
                "Your tools still work: use the FluxFlow icon next to the clock and the hotkeys (F6 Auto-walk, F7 Auto-attack, " +
                "F8 Auto-fish, F9 debug pictures, F10 scan markers). If this happens again, reinstall the Microsoft Edge " +
                "WebView2 Runtime:\nhttps://developer.microsoft.com/microsoft-edge/webview2/",
                "FluxFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>The tools that were saved as on start for real once the window is up (V1.5's Shown handler).</summary>
    void OnFirstShown()
    {
        ApplyMultiInstance(true);   // multiple windows start allowed, as in V1.5
        RefreshRunning();
        _timer.Start();
        if (_settings.SaverOn) ApplySaver();
        if (_settings.StuckAlertOn) ApplyStuck();
        _watchTimer.Start();
        if (_settings.ReportOn) ApplyReport();
        if (_settings.RejoinOn) ApplyRejoin();
        _presenceTimer.Start();
        _ = RefreshPresenceAsync();
        _updateTimer.Start();
        if (_settings.CheckUpdates) _ = CheckForUpdateLaterAsync();
        if (_settings.XpCounterOn) _xp.Start();
        _walkTimer.Start();
        _stateTimer.Start();
        UpdateTrayText();
    }

    void OnClosing()
    {
        _closing = true;
        _launchCts?.Cancel();
        _stateTimer.Stop();
        _saveTimer.Stop();
        _timer.Stop();
        _afkTimer.Stop();
        _fisher.Stop();
        _walker.Stop();
        _walkTimer.Stop();
        _clicker.Stop();
        _xp.Stop();
        _watchTimer.Stop();
        _reportTimer.Stop();
        _rejoinTimer.Stop();
        _presenceTimer.Stop();
        _updateTimer.Stop();
        _saverTimer.Stop();
        _saver.Stop();   // gives every Roblox window its normal priority back
        KeepAwake.Set(false);
        _tray.Visible = false;   // otherwise the icon stays next to the clock until the mouse touches it
        _tray.Dispose();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsSettingChanged;
        _dialogs.CancelAll();    // a question still open is answered "no"
        SaveSettings();          // also keeps the route and what smart hunting learned
        _singleton.Dispose();
        _loginLock.Dispose();
    }

    // =================================================================== tray icon

    /// <summary>
    /// The icon next to the clock: right-click for a menu with the tools, click to open FluxFlow. When "Minimizing hides
    /// FluxFlow to the tray" is on, minimizing takes FluxFlow off the taskbar; the hotkeys keep working.
    /// </summary>
    void BuildTray()
    {
        _tray.Icon = Theme.AppIcon ?? SystemIcons.Application;
        _tray.Text = $"FluxFlow {AppInfo.Label}";

        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open FluxFlow") { Font = new Font(menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => RestoreFromTray();
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());

        var toggles = new (string Text, string Tool)[]
        {
            ("Anti-AFK", "afk"), ("Auto-fish (F8)", "fish"), ("Auto-attack (F7)", "attack"),
            ("Auto-walk (F6)", "walk"), ("Auto-rejoin", "rejoin"), ("Progress report", "report")
        };
        var items = new List<(ToolStripMenuItem Item, string Tool)>();
        foreach (var (text, tool) in toggles)
        {
            var item = new ToolStripMenuItem(text) { CheckOnClick = false };
            item.Click += (_, _) => FlipTool(tool);
            menu.Items.Add(item);
            items.Add((item, tool));
        }
        menu.Items.Add(new ToolStripSeparator());
        var exit = new ToolStripMenuItem("Exit FluxFlow");
        exit.Click += (_, _) => Close();
        menu.Items.Add(exit);
        menu.Opening += (_, _) =>
        {
            foreach (var (item, tool) in items) item.Checked = IsToolOn(tool);
        };

        _tray.ContextMenuStrip = menu;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
        _tray.Visible = true;

        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && _settings.TrayOnMinimize)
            {
                Hide();
                if (!_trayTipShown)
                {
                    _trayTipShown = true;
                    _tray.ShowBalloonTip(4000, "FluxFlow is still running",
                        "It's down here next to the clock. Click the icon to open it again; the hotkeys keep working.", ToolTipIcon.Info);
                }
            }
        };
    }

    void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    /// <summary>A tray menu item or a hotkey: the tool goes on if it is off and off if it is on.</summary>
    void FlipTool(string tool)
    {
        SetTool(tool, !IsToolOn(tool));
        PushStateSoon();
    }

    // =================================================================== hotkeys

    // F8 toggles auto-fish, F7 auto-attack and F6 auto-walk from anywhere, including while the game has focus.
    // F10 scans the minimap markers for the walking route. F9 saves a debug snapshot.
    const int WmHotkey = 0x0312;
    const int FishHotkeyId = 0x4D52;   // arbitrary id
    const int DebugHotkeyId = 0x4D53;
    const int AttackHotkeyId = 0x4D54;
    const int WalkHotkeyId = 0x4D55;
    const int ScanHotkeyId = 0x4D56;
    const uint ModNoRepeat = 0x4000;

    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.SetTitleBar(this, IsDarkTheme());

        if (!RegisterHotKey(Handle, FishHotkeyId, ModNoRepeat, (uint)Keys.F8))
            HotkeyTaken("fish", "F8 is already used by another app, so the Auto-fish hotkey isn't available. The switch still works.");
        RegisterHotKey(Handle, DebugHotkeyId, ModNoRepeat, (uint)Keys.F9);
        if (!RegisterHotKey(Handle, AttackHotkeyId, ModNoRepeat, (uint)Keys.F7))
            HotkeyTaken("attack", "F7 is already used by another app, so the Auto-attack hotkey isn't available. The switch still works.");
        if (!RegisterHotKey(Handle, WalkHotkeyId, ModNoRepeat, (uint)Keys.F6))
            HotkeyTaken("walk", "F6 is already used by another app, so the Auto-walk hotkey isn't available. The switch still works.");
        RegisterHotKey(Handle, ScanHotkeyId, ModNoRepeat, (uint)Keys.F10);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, FishHotkeyId);
        UnregisterHotKey(Handle, DebugHotkeyId);
        UnregisterHotKey(Handle, AttackHotkeyId);
        UnregisterHotKey(Handle, WalkHotkeyId);
        UnregisterHotKey(Handle, ScanHotkeyId);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            switch (m.WParam.ToInt32())
            {
                case FishHotkeyId:
                    FlipTool("fish");
                    return;
                case AttackHotkeyId:
                    FlipTool("attack");
                    return;
                case WalkHotkeyId:
                    FlipTool("walk");
                    return;
                case ScanHotkeyId:
                    _ = ScanMarkersAsync(countdown: false);
                    return;
                case DebugHotkeyId:
                    _ = SaveDebugSnapshotAsync(countdown: false);
                    return;
            }
        }
        base.WndProc(ref m);
    }

    /// <summary>A hotkey another app already has: said once, and shown in that tool's status line while it is off.</summary>
    void HotkeyTaken(string tool, string text)
    {
        _hotkeyProblems[tool] = text;
        SetStatus(text);
    }
}
