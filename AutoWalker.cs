using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// Walks the character for you: follows the stops of a route you set up from your map markers, and/or chases the
/// monsters it can see, so Auto-attack has something to hit. The decisions are made by <see cref="WalkBrain"/>; this
/// class is the "eyes and hands": it looks at the pictures of the minimap and the monsters' health bars (screen
/// capture only) and presses W, S, Space and the left/right arrow keys like a person would.
///
/// Safety rules:
///  - It only acts while a Roblox window is the focused window. If you click away, every key it holds is let go at once.
///  - F6 (or the switch) turns it off; so does closing FluxFlow. Keys are always released, even on an error.
///  - It never reads or changes the game's memory. It only looks at the screen and presses keys.
///
/// Needs Shift-Lock in the game (the character turns with the camera, and the minimap arrow shows where it faces).
/// </summary>
sealed class AutoWalker : IDisposable
{
    // ---- settings the window changes (read again every tick, so they apply while running) ----
    public RouteMap Map { get; set; } = new();
    public bool PingPong { get; set; }
    public double DwellSeconds { get; set; } = 3;
    public bool Hunt { get; set; }
    public bool AttackAtStops { get; set; } = true;
    public float ReachPx { get; set; } = 4f;
    public float StopBarY { get; set; } = 625f;
    public float AimX { get; set; } = 1230f;
    /// <summary>Smart hunting: go for the monster worth the most XP per second (see MobBook) instead of the nearest.</summary>
    public bool SmartHunt { get; set; }
    /// <summary>Back out of lava when "The lava burns!" shows and learn a way around. Off: walk straight through.</summary>
    public bool AvoidLava { get; set; }
    /// <summary>Press <see cref="DashKey"/> (the game's shadow mode) on long walks and to cross lava, at most every <see cref="DashEvery"/> s.</summary>
    public bool Dash { get; set; }
    public Keys DashKey { get; set; } = Keys.Q;
    public double DashEvery { get; set; } = 6;
    /// <summary>Turn the camera with the mouse (much faster) if it follows it; tested when Auto-walk starts. Else the arrow keys.</summary>
    public bool TurnWithMouse { get; set; } = true;
    /// <summary>After dying the weapon is put away: press <see cref="WeaponKey"/> when hotbar slot 1 is not in hand (checked after).</summary>
    public bool KeepWeapon { get; set; } = true;
    public Keys WeaponKey { get; set; } = Keys.D1;
    /// <summary>After dying sprint (a toggle) is off: press <see cref="SprintKey"/> when walking is clearly slower than usual.</summary>
    public bool KeepSprint { get; set; } = true;
    public Keys SprintKey { get; set; } = Keys.ShiftKey;
    /// <summary>What smart hunting has learned. It keeps learning while Hunt is on, even with SmartHunt off.</summary>
    public MobBook Book { get; set; } = new();
    /// <summary>All XP gained so far by the XP counter, or null while the XP counter is off (then nothing is learned).</summary>
    public Func<long?>? XpGained { get; set; }

    // ---- what the outside can read ----
    public bool IsRunning => _thread != null;
    public DateTime LastActivityUtc => new(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);
    public string PauseReason => _pauseReason;
    public int LastPid => _lastPid;
    public string Status => _status;
    /// <summary>True while the walker wants the auto-attack to click (a monster is in reach, or waiting at a stop).</summary>
    public bool AttackGateOpen => _gate;
    public bool Calibrated => _calibrated;
    public event Action<string>? Log;

    // Scan codes (keyboard positions): W, S, Space, and the two arrow keys (extended).
    const ushort ScanW = 0x11, ScanS = 0x1F, ScanSpace = 0x39, ScanLeft = 0x4B, ScanRight = 0x4D;

    Thread? _thread;
    CancellationTokenSource? _cts;
    long _lastActivityTicks = DateTime.UtcNow.Ticks;
    volatile string _pauseReason = "";
    volatile string _status = "";
    volatile int _lastPid;
    volatile bool _gate;
    volatile bool _calibrated;
    bool _wDown, _sDown;
    RouteMap _activeMap = new();

    public void Start()
    {
        if (_thread != null) return;
        _pauseReason = "";
        _status = "Starting...";
        _gate = false;
        _calibrated = false;
        _activeMap = Map.Clone();   // the route can be edited while we walk; this run keeps the route it started with
        Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _thread = new Thread(() => Loop(token)) { IsBackground = true, Name = "FluxFlow auto-walk" };
        _thread.Start();
    }

    public void Stop()
    {
        if (_thread == null) return;
        _cts?.Cancel();
        _thread.Join(2000);
        _thread = null;
        _cts?.Dispose();
        _cts = null;
        _gate = false;
        _pauseReason = "";
        Log?.Invoke("Auto-walk stopped.");
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ the loop

    void Loop(CancellationToken ct)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));   // physical pixels, same as the other tools
        timeBeginPeriod(1);

        var clock = Stopwatch.StartNew();
        var cfg = new WalkBrain.Settings();
        var brain = new WalkBrain(cfg);
        var weapon = new WeaponWatch();
        lock (_logLock) _log.Clear();
        HashSet<int> pids = new();
        long nextPidRefresh = 0;
        long lastJumpMs = -10000;
        int tick = 0;
        string lastStatus = "";
        string lastLava = "";
        var stuckTimes = new Queue<DateTime>();
        int lastStuck = 0;
        List<MobFinder.Bar>? lastBars = null;
        double lastLearnAt = -1;
        long lastGained = -1;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                long tickStart = clock.ElapsedMilliseconds;
                try
                {

                    if (tickStart >= nextPidRefresh)
                    {
                        pids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
                        nextPidRefresh = tickStart + 2000;
                    }

                    IntPtr hwnd = GetForegroundWindow();
                    if (!AutoFisher.TryGetClientArea(hwnd, pids, out Rectangle client))
                    {
                        ReleaseKeys();
                        _gate = false;
                        _pauseReason = "no Roblox window is in front";
                        Pause(ct, 200);
                        continue;
                    }
                    GetWindowThreadProcessId(hwnd, out uint windowPid);
                    _lastPid = (int)windowPid;

                    // settings may have changed in the window
                    cfg.Map = _activeMap;
                    cfg.PingPong = PingPong;
                    cfg.DwellSeconds = DwellSeconds;
                    cfg.Hunt = Hunt;
                    cfg.AttackAtStops = AttackAtStops;
                    cfg.AvoidLava = AvoidLava;
                    cfg.Dash = Dash;
                    cfg.DashEvery = DashEvery;
                    cfg.TurnWithMouse = TurnWithMouse;
                    cfg.KeepSprint = KeepSprint;
                    cfg.ReachPx = ReachPx;
                    cfg.StopBarY = StopBarY;
                    cfg.AimX = AimX;
                    MobBook book = Book;
                    cfg.Worth = SmartHunt ? b => book.Worth(b.LabelWidth, b.LabelWarm, brain.DistToReach(b)) : null;

                    // ---- look
                    MinimapReader.State? mini = ReadMinimap(client);
                    var obs = new WalkBrain.Obs { Now = clock.ElapsedMilliseconds / 1000.0 };
                    if (mini != null)
                    {
                        obs.HaveHeading = true;
                        obs.Heading = mini.HeadingDeg;
                        obs.PinOffsets = mini.Pins.Select(p => new PointF(p.X - MinimapReader.Center.X, p.Y - MinimapReader.Center.Y)).ToList();
                    }
                    obs.InLava = (AvoidLava || Dash) && ReadLava(client);   // Dash: the warning says when to dash
                    if ((Hunt || AttackAtStops) && tick % 2 == 0)   // (at stops it only clicks with a monster near)
                    {
                        lastBars = ReadBars(client);
                        obs.Bars = lastBars;
                    }
                    tick++;

                    // ---- decide
                    WalkBrain.Cmd cmd = brain.Step(obs);
                    _calibrated = brain.Calibrated;

                    // ---- act (the window may have lost focus while we were looking: check again)
                    if (GetForegroundWindow() != hwnd)
                    {
                        ReleaseKeys();
                        _gate = false;
                        AddLog($"{obs.Now:0.00} Roblox not in front: keys let go, nothing done");
                        continue;
                    }
                    Execute(cmd, clock, ref lastJumpMs);
                    AddLog(brain.LogLine(obs, cmd));
                    if (cmd.Sprint) AddLog($"{obs.Now:0.00} sprint key pressed ({(Keys)SprintKey})");
                    if (KeepWeapon && Hunt && tick % 25 == 3) KeepWeaponInHand(client, obs.Now, weapon);
                    if (tick % 25 == 1) lock (_logLock) _logHeader = brain.LogHeader();
                    _gate = cmd.AttackGate;
                    _status = cmd.Status;

                    // ---- learn which monsters are worth it (time spent on each type, XP that came after a fight).
                    // Only while the XP counter runs: without it no kill is ever seen and every type would look worthless.
                    double stepDt = lastLearnAt < 0 ? WalkBrain.TickMs / 1000.0 : Math.Min(0.6, obs.Now - lastLearnAt);
                    lastLearnAt = obs.Now;
                    if (XpGained?.Invoke() is long gained)
                    {
                        if (Hunt && brain.Chasing is MobFinder.Bar chased)
                            book.Engage(chased.LabelWidth, chased.LabelWarm, obs.Now, stepDt, brain.DistToReach(chased));
                        if (lastGained >= 0 && gained > lastGained) book.Credit(gained - lastGained, obs.Now);
                        lastGained = gained;
                    }
                    else lastGained = -1;

                    // ---- report
                    bool bad = brain.Lost || brain.CalibrationFailed || cmd.Status.StartsWith("Cannot read") ||
                               cmd.Status.StartsWith("Looking for the route") || cmd.Status.StartsWith("Nothing to do");
                    if (brain.StuckCount != lastStuck) { lastStuck = brain.StuckCount; stuckTimes.Enqueue(DateTime.UtcNow); }
                    while (stuckTimes.Count > 0 && DateTime.UtcNow - stuckTimes.Peek() > TimeSpan.FromMinutes(4)) stuckTimes.Dequeue();
                    bool stuckLoop = stuckTimes.Count >= 6;
                    // Lava that keeps getting in the way (no way around it on the route, or again and again while hunting)
                    // counts like a stuck loop: it is shown as the pause reason, and the stuck alert fires if it goes on.
                    string lava = brain.LavaTrouble;
                    if (stuckLoop) _pauseReason = "it keeps getting stuck on something";
                    else if (bad) _pauseReason = cmd.Status;
                    else _pauseReason = lava;
                    if (!bad && !stuckLoop && lava.Length == 0) Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

                    if (cmd.Status != lastStatus && (bad || cmd.Status.StartsWith("Reached") || cmd.Status.StartsWith("Stuck") || cmd.Status.StartsWith("Lava") || cmd.Status.StartsWith("Testing")))
                        Log?.Invoke("Auto-walk: " + cmd.Status);
                    lastStatus = cmd.Status;
                    if (lava != lastLava)
                        Log?.Invoke(lava.Length > 0 ? "Auto-walk: lava keeps getting in the way: " + lava + "." : "Auto-walk: lava no longer gets in the way.");
                    lastLava = lava;


                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ReleaseKeys();
                    _gate = false;
                    _pauseReason = "internal error: " + ex.GetType().Name;
                    Log?.Invoke("Auto-walk hit a problem (" + ex.GetType().Name + ": " + ex.Message + ") and will try again.");
                    Pause(ct, 500);
                    continue;
                }

                // ---- wait for the rest of the tick
                long wait = WalkBrain.TickMs - (clock.ElapsedMilliseconds - tickStart);
                if (wait > 1) Pause(ct, (int)wait);
            }
        }
        finally
        {
            ReleaseKeys();
            _gate = false;
            timeEndPeriod(1);
        }
    }

    static void Pause(CancellationToken ct, int ms)
    {
        try { Task.Delay(ms, ct).Wait(ct); } catch (OperationCanceledException) { } catch (AggregateException) { }
    }

    // ------------------------------------------------------------------ pressing keys

    void Execute(WalkBrain.Cmd cmd, Stopwatch clock, ref long lastJumpMs)
    {
        SetKey(ScanW, false, cmd.Forward, ref _wDown);
        SetKey(ScanS, false, cmd.Back, ref _sDown);

        if (cmd.Jump && clock.ElapsedMilliseconds - lastJumpMs > 450)
        {
            lastJumpMs = clock.ElapsedMilliseconds;
            AntiAfk.SendScanCode(ScanSpace, keyUp: false);
            Thread.Sleep(25);
            AntiAfk.SendScanCode(ScanSpace, keyUp: true);
        }

        if (cmd.Dash) TapKey(DashKey);
        if (cmd.Sprint) TapKey(SprintKey);

        if (cmd.TurnMs != 0 && cmd.Mouse)
        {
            AutoClicker.MoveMouseBy(cmd.TurnMs);
        }
        else if (cmd.TurnMs != 0)
        {
            ushort scan = cmd.TurnMs > 0 ? ScanRight : ScanLeft;
            AntiAfk.SendScanCode(scan, keyUp: false, extended: true);
            try { Thread.Sleep(Math.Abs(cmd.TurnMs)); }
            finally { AntiAfk.SendScanCode(scan, keyUp: true, extended: true); }
        }
    }

    /// <summary>Taps any key (a System.Windows.Forms.Keys value) by its hardware scan code, as the other tools do.</summary>
    static void TapKey(Keys key)
    {
        uint mapped = MapVirtualKeyW((uint)key, 4);   // MAPVK_VK_TO_VSC_EX: scan code, 0xE0 prefix for extended keys
        ushort scan = (ushort)(mapped & 0xFF);
        if (scan == 0) return;
        bool extended = (mapped & 0xFF00) is 0xE000 or 0xE100;
        AntiAfk.SendScanCode(scan, keyUp: false, extended);
        try { Thread.Sleep(30); }
        finally { AntiAfk.SendScanCode(scan, keyUp: true, extended); }
    }

    static void SetKey(ushort scan, bool extended, bool want, ref bool isDown)
    {
        if (want == isDown) return;
        AntiAfk.SendScanCode(scan, keyUp: !want, extended: extended);
        isDown = want;
    }

    void ReleaseKeys()
    {
        // Only keys we are really holding are let go (the arrow keys are never held across ticks: each press is released
        // right away in Execute, even on an error), so nothing is ever sent to another program for no reason.
        SetKey(ScanW, false, false, ref _wDown);
        SetKey(ScanS, false, false, ref _sDown);
    }

    // ------------------------------------------------------------------ looking at the screen

    /// <summary>Takes a picture of a part of the screen.</summary>
    static PixFrame? Grab(Rectangle area)
    {
        if (area.Width <= 0 || area.Height <= 0) return null;
        try
        {
            using var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
                g.CopyFromScreen(area.X, area.Y, 0, 0, area.Size, CopyPixelOperation.SourceCopy);
            return PixFrame.FromBitmap(bmp);
        }
        catch
        {
            return null;   // the screen could not be copied (locked screen, remote session...): try again next tick
        }
    }

    static MinimapReader.State? ReadMinimap(Rectangle client)
    {
        Rectangle roi = MinimapReader.ClientRoi(client.Size);
        PixFrame? shot = Grab(new Rectangle(client.X + roi.X, client.Y + roi.Y, roi.Width, roi.Height));
        if (shot == null) return null;
        PixFrame mm = shot.Resize(MinimapReader.RoiRef.Width, MinimapReader.RoiRef.Height);
        return MinimapReader.Read(mm);
    }

    static List<MobFinder.Bar>? ReadBars(Rectangle client)
    {
        var (y0, h) = MobFinder.BandRows(client.Height);
        PixFrame? shot = Grab(new Rectangle(client.X, client.Y + y0, client.Width, h));
        if (shot == null) return null;
        return MobFinder.Find(MobFinder.BandToRef(shot)).Select(b => b with { TopY = b.TopY + MobFinder.Band0 }).ToList();
    }

    /// <summary>Is the game's "The lava burns!" warning on screen?</summary>
    /// <summary>What the weapon check knows (one per run).</summary>
    sealed class WeaponWatch
    {
        public int NotInHand;                 // checks in a row that saw it put away
        public double PressedAt = -1, WaitUntil = -100;
        public int Fails;                     // presses after which it was still not in hand
        public bool GivenUp;
    }

    /// <summary>
    /// After dying the weapon is put away and clicking does nothing (28.11: hours of hitting the air). Every 2 s it looks
    /// at the hotbar; put away on two looks in a row: press the weapon key, then check it is in hand. Not in hand after
    /// the press: wait a minute and try once more, then leave it (the key toggles the weapon, so it never keeps pressing).
    /// </summary>
    void KeepWeaponInHand(Rectangle client, double now, WeaponWatch w)
    {
        if (w.GivenUp) return;
        Rectangle a = Hotbar.AreaIn(client.Size);
        PixFrame? shot = Grab(new Rectangle(client.X + a.X, client.Y + a.Y, a.Width, a.Height));
        Hotbar.Hand hand = shot == null ? Hotbar.Hand.Unknown : Hotbar.FirstSlot(Hotbar.ToRef(shot));
        if (w.PressedAt >= 0)
        {
            if (hand == Hotbar.Hand.InHand) { AddLog($"{now:0.00} weapon in hand again"); w.PressedAt = -1; w.Fails = 0; }
            else if (now - w.PressedAt > 1.5)
            {
                w.PressedAt = -1;
                w.Fails++;
                w.WaitUntil = now + 60;
                AddLog($"{now:0.00} weapon key pressed, but slot 1 is still not in hand ({hand})");
                if (w.Fails >= 2) { w.GivenUp = true; AddLog($"{now:0.00} weapon: not trying again this run"); }
            }
            return;
        }
        if (hand != Hotbar.Hand.NotInHand) { w.NotInHand = 0; return; }
        if (++w.NotInHand < 2 || now < w.WaitUntil) return;
        TapKey(WeaponKey);
        w.PressedAt = now;
        w.NotInHand = 0;
        AddLog($"{now:0.00} weapon put away (slot 1 not in hand): pressed {WeaponKey}");
    }

    static bool ReadLava(Rectangle client)
    {
        Rectangle a = LavaBanner.AreaIn(client.Size);
        PixFrame? shot = Grab(new Rectangle(client.X + a.X, client.Y + a.Y, a.Width, a.Height));
        return shot != null && LavaBanner.Seen(LavaBanner.ToRef(shot));
    }

    // ------------------------------------------------------------------ route set-up

    /// <summary>
    /// Looks at the minimap of the focused Roblox window and returns the map markers it shows (as offsets from the player),
    /// or null with a message in <paramref name="error"/>. Call it from a worker thread; add the result to the map with
    /// <see cref="RouteMap.AddScan"/> on the window's thread. Stand where markers show, scan; walk so that some of the same
    /// markers are still visible, scan again; and so on. Markers seen twice are joined into one map.
    /// </summary>
    public static List<PointF>? CaptureMarkers(out string error)
    {
        List<PointF>? result = null;
        string message = "Scan failed.";
        var worker = new Thread(() => result = CaptureCore(out message)) { IsBackground = true, Name = "FluxFlow scan" };
        worker.Start();
        if (!worker.Join(8000)) { error = "Scan timed out."; return null; }
        error = message;
        return result;
    }

    static List<PointF>? CaptureCore(out string error)
    {
        error = "";
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        var pids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
        if (!AutoFisher.TryGetClientArea(GetForegroundWindow(), pids, out Rectangle client))
        {
            error = "Click into a Roblox window first, then press F10.";
            return null;
        }

        MinimapReader.State? mini = ReadMinimap(client);
        if (mini == null)
        {
            error = "Can't find the minimap arrow. Is the window 2560x1440 (or 16:9) with the minimap in the top right, and Shift-Lock on?";
            return null;
        }
        return mini.Pins.Select(p => new PointF(p.X - MinimapReader.Center.X, p.Y - MinimapReader.Center.Y)).ToList();
    }

    // ------------------------------------------------------------------ troubleshooting pictures (F9)

    // The walker's last 30 s, one line a step (see WalkBrain.LogLine): F9 saves it, to see what went wrong in the game.
    readonly object _logLock = new();
    readonly Queue<string> _log = new();
    string _logHeader = "";
    const int LogLines = 400;                 // about 30 s at 80 ms a step

    void AddLog(string line)
    {
        lock (_logLock)
        {
            _log.Enqueue(line);
            while (_log.Count > LogLines) _log.Dequeue();
        }
    }

    /// <summary>Saves the walker's last 30 s (F9) next to the other debug files. Returns a short message, "" when there is nothing.</summary>
    public string SaveLog()
    {
        string[] lines;
        string header;
        lock (_logLock) { lines = _log.ToArray(); header = _logHeader; }
        if (lines.Length == 0) return "";
        try
        {
            string dir = Path.Combine(AppPaths.DataDir, "debug");
            Directory.CreateDirectory(dir);
            File.WriteAllLines(Path.Combine(dir, $"walk-log-{DateTime.Now:yyyyMMdd_HHmmss}.txt"),
                new[] { "FluxFlow walk log: the walker's last 30 s, one line a step (80 ms). Bars: (x, y on a 2560x1440 screen, health).", header, "" }
                    .Concat(lines));
            return "Walk log saved.";
        }
        catch (Exception ex)
        {
            return "Walk log failed: " + ex.GetType().Name;
        }
    }

    /// <summary>
    /// Saves what the walker sees (minimap with the arrow and markers marked, and the monster bars) next to the other F9 files.
    /// Returns a short message.
    /// </summary>
    public static string SaveDebug()
    {
        string result = "";
        var worker = new Thread(() => result = DebugCore()) { IsBackground = true, Name = "FluxFlow walk debug" };
        worker.Start();
        return worker.Join(10000) ? result : "";
    }

    static string DebugCore()
    {
        try
        {
            SetThreadDpiAwarenessContext(new IntPtr(-4));
            var pids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
            if (!AutoFisher.TryGetClientArea(GetForegroundWindow(), pids, out Rectangle client)) return "";

            string dir = Path.Combine(AppPaths.DataDir, "debug");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            // minimap
            Rectangle roi = MinimapReader.ClientRoi(client.Size);
            PixFrame? shot = Grab(new Rectangle(client.X + roi.X, client.Y + roi.Y, roi.Width, roi.Height));
            string text = $"walk debug {stamp}: window {client.Width}x{client.Height}, minimap area {roi}";
            if (shot != null)
            {
                PixFrame mm = shot.Resize(MinimapReader.RoiRef.Width, MinimapReader.RoiRef.Height);
                MinimapReader.State? st = MinimapReader.Read(mm);
                using Bitmap big = new Bitmap(mm.ToBitmap(), mm.W * 3, mm.H * 3);
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using var cyan = new Pen(Color.Cyan, 2);
                    float cx = MinimapReader.Center.X * 3 + 1.5f, cy = MinimapReader.Center.Y * 3 + 1.5f;
                    g.DrawEllipse(cyan, cx - 6, cy - 6, 12, 12);
                    if (st != null)
                    {
                        double h = st.HeadingDeg * Math.PI / 180;
                        g.DrawLine(new Pen(Color.Yellow, 3), cx, cy, (float)(cx + Math.Sin(h) * 60), (float)(cy - Math.Cos(h) * 60));
                        foreach (PointF p in st.Pins) g.DrawEllipse(new Pen(Color.Lime, 2), p.X * 3 - 9 + 1.5f, p.Y * 3 - 9 + 1.5f, 18, 18);
                        text += $"\r\n  arrow found: heading {st.HeadingDeg:0} degrees (0 = north, 90 = east), {st.Pins.Count} marker(s) seen, shape agreement {st.AgreementDeg:0} deg";
                    }
                    else text += "\r\n  arrow NOT found (the cyan circle marks where the player should be)";
                }
                big.Save(Path.Combine(dir, $"walk-minimap-{stamp}.png"), ImageFormat.Png);
            }

            // monsters
            List<MobFinder.Bar>? bars = ReadBars(client);
            if (bars != null)
            {
                text += $"\r\n  monster bars: {bars.Count}" + string.Concat(bars.Select(b => $" ({b.CenterX:0},{b.TopY:0} hp {b.Hp:P0} name {b.LabelWidth} px{(b.LabelWarm ? " orange" : "")})"));
            }
            text += $"\r\n  lava warning: {(ReadLava(client) ? "SEEN" : "not seen")}";

            // weapon (hotbar slot 1)
            Rectangle ha = Hotbar.AreaIn(client.Size);
            PixFrame? hs = Grab(new Rectangle(client.X + ha.X, client.Y + ha.Y, ha.Width, ha.Height));
            if (hs != null)
            {
                Hotbar.Hand hand = Hotbar.FirstSlot(Hotbar.ToRef(hs), out int slots, out double ratio);
                string said = hand switch { Hotbar.Hand.InHand => "in hand", Hotbar.Hand.NotInHand => "PUT AWAY", _ => "not known" };
                text += $"\r\n  weapon (slot 1): {said}" + (slots > 0 ? $" ({slots} slots, slot 1 frame {ratio:0.00} times as bright as the others)" : " (hotbar not found)");
            }

            File.WriteAllText(Path.Combine(dir, $"walk-{stamp}.txt"), text);
            return $"Walk debug saved in {dir}.";
        }
        catch (Exception ex)
        {
            return "Walk debug failed: " + ex.GetType().Name;
        }
    }

    // ------------------------------------------------------------------ Windows calls

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
}
