using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// Plays the fishing minigame for you by LOOKING at the screen, nothing more.
///
/// Every few milliseconds it grabs a thin strip of the focused Roblox window where the minigame bar is
/// drawn, finds the gold "catch zone" and the orange fish, and taps B when the fish is (about to be)
/// inside the zone. Optionally it also casts (B or E, your choice) when the "Cast" prompt is on screen.
///
/// What it does NOT do: it never reads the game's memory or network traffic and never touches the Roblox
/// process. It only reads pixels and sends ordinary key presses, and only while a Roblox window is the
/// focused window. That also means it can only work on ONE window at a time (the one you're looking at).
///
/// Positions are fractions of the Roblox window, and colours were measured on screenshots of the game's UI
/// at 2560x1440, so it scales with window size. If the game's UI changes, these constants are what to update.
/// </summary>
sealed class AutoFisher : IDisposable
{
    // ---- where things are, as fractions of the Roblox client area ----------------------------------------
    // The reeling bar (the dark strip holding the fish and the gold zone).
    // The strip covers only the inside of the bar (x 1060-1500 at 1440p). The newer, ornate gold frame around the
    // minigame sits just outside it, and must stay outside or its gold edges would be mistaken for the zone.
    const double BarX0 = 0.414, BarX1 = 0.586, BarY0 = 0.826, BarY1 = 0.853;
    // Area searched for the "Cast" prompt box (it floats near the water, so it isn't at a fixed spot).
    const double PromptX0 = 0.15, PromptX1 = 0.85, PromptY0 = 0.10, PromptY1 = 0.70;

    // ---- colours (R, G, B) -------------------------------------------------------------------------------
    const int GoldR = 187, GoldG = 163, GoldB = 83;            // the catch zone
    const int BorderR = 120, BorderG = 186, BorderB = 214;     // light-blue frame of the prompt box (older game look)

    // Hardware scan codes. B hits the reeling minigame (the game says "[B] or click"). Casting is B or E
    // depending on the setting: the game's prompt and its wiki say E, but players report B.
    const ushort ScanB = 0x30;
    const ushort ScanE = 0x12;

    /// <summary>Also press the cast key when a "Cast" style prompt is visible and no minigame is running.</summary>
    public bool AutoCast { get; set; }

    /// <summary>True = cast with E (what the prompt shows), false = cast with B.</summary>
    public bool CastWithE { get; set; }

    /// <summary>True = reel with E, false = reel with B. The minigame now says "[E] or click"; B worked before.</summary>
    public bool ReelWithE { get; set; }

    /// <summary>
    /// How far ahead (in milliseconds) to aim. The fish keeps moving while the key press travels to the game,
    /// so we press when the fish WILL be in the zone. Raise it if presses land late, lower it if they land early.
    /// </summary>
    public int LeadMs { get; set; } = 40;

    public bool IsRunning => _thread != null;

    /// <summary>When Auto-fish last did something useful (saw the minigame, reeled or cast). Used by the stuck alert.</summary>
    public DateTime LastActivityUtc => new(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);

    /// <summary>Why Auto-fish isn't working right now ("" while it is). Used by the stuck alert.</summary>
    public string PauseReason => _pauseReason;

    /// <summary>True when the Roblox window Auto-fish was tied to has closed. Used by the stuck alert.</summary>
    public bool LockedWindowClosed => _lockedWindowClosed;

    /// <summary>Process id of the Roblox window Auto-fish is (or was last) tied to; 0 if none yet. Used by the stuck alert.</summary>
    public int FishingPid => _fishingPid;

    /// <summary>Progress messages. Raised on a background thread.</summary>
    public event Action<string>? Log;

    Thread? _thread;
    CancellationTokenSource? _cts;
    int _reels;
    int _casts;
    long _lastActivityTicks = DateTime.UtcNow.Ticks;
    volatile string _pauseReason = "";
    volatile bool _lockedWindowClosed;
    int _lockedPid;   // the one Roblox process Auto-fish works in (0 = not chosen yet)
    volatile int _fishingPid;   // same, but kept after the window closes so the alert can still name the account

    void MarkActivity() => Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

    public void Start()
    {
        if (_thread != null) return;

        _reels = 0;
        _casts = 0;
        _lockedPid = 0;
        _fishingPid = 0;
        _lockedWindowClosed = false;
        _pauseReason = "no Roblox window is focused";
        MarkActivity();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _thread = new Thread(() => Loop(token)) { IsBackground = true, Name = "FluxFlow auto-fish" };
        _thread.Start();
        WriteLog("started");
    }

    public void Stop()
    {
        if (_thread == null) return;

        _cts?.Cancel();
        _thread.Join(1500);
        _thread = null;
        _cts?.Dispose();
        _cts = null;
        WriteLog($"stopped ({_reels} reels, {_casts} casts)");
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ main loop

    void Loop(CancellationToken ct)
    {
        // Use physical-pixel coordinates on this thread, whatever DPI mode the rest of the app uses.
        SetThreadDpiAwarenessContext(new IntPtr(-4));   // PER_MONITOR_AWARE_V2
        timeBeginPeriod(1);                              // finer sleep granularity = steadier timing

        using var barGrab = new ScreenGrabber();
        using var promptGrab = new ScreenGrabber();
        var clock = Stopwatch.StartNew();

        HashSet<int> robloxPids = new();
        long nextPidRefresh = 0;
        long nextPromptCheck = 0;
        long nextCast = 0;
        long nextPress = 0;
        long rearmAt = 0;
        long lastZoneSeen = long.MinValue / 2;
        long lastFishT = 0;
        double lastFishX = double.NaN;
        double velocity = 0;               // fish speed in pixels per millisecond (smoothed)
        bool armed = true;                 // false right after a press, until the fish leaves the zone
        bool wasFocused = false;           // for the log: is a Roblox window the focused window?
        bool? lastPromptSeen = null;       // for the log: only report when the prompt appears/disappears

        try
        {
            while (!ct.IsCancellationRequested)
            {
                long now = clock.ElapsedMilliseconds;

                if (now >= nextPidRefresh)
                {
                    robloxPids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
                    nextPidRefresh = now + 2000;
                }

                // If the Roblox window we were tied to has gone, say so (the stuck alert listens) and let the
                // next Roblox window you focus become the new one.
                if (_lockedPid != 0 && !robloxPids.Contains(_lockedPid))
                {
                    _lockedPid = 0;
                    _lockedWindowClosed = true;
                    WriteLog("the Roblox window Auto-fish was using has closed");
                }

                // Only ever act on the Roblox window you're currently looking at.
                IntPtr hwnd = GetForegroundWindow();
                if (!TryGetClientArea(hwnd, robloxPids, out Rectangle client))
                {
                    _pauseReason = "no Roblox window is focused";
                    if (wasFocused)
                    {
                        WriteLog("no Roblox window is focused (paused)");
                        wasFocused = false;
                    }
                    lastFishX = double.NaN;
                    Thread.Sleep(150);
                    continue;
                }

                // Tie Auto-fish to the first Roblox window it sees in front, and ignore the other windows.
                GetWindowThreadProcessId(hwnd, out uint frontPid);
                if (_lockedPid == 0)
                {
                    _lockedPid = (int)frontPid;
                    _fishingPid = _lockedPid;
                    _lockedWindowClosed = false;
                    WriteLog($"Auto-fish is tied to this Roblox window (process {frontPid}); your other Roblox windows are ignored");
                }
                else if (_lockedPid != (int)frontPid)
                {
                    _pauseReason = "a different Roblox window is focused";
                    if (wasFocused)
                    {
                        WriteLog("a different Roblox window is focused (paused): Auto-fish only works in the window it started in");
                        wasFocused = false;
                    }
                    lastFishX = double.NaN;
                    Thread.Sleep(150);
                    continue;
                }

                _pauseReason = "";

                if (!wasFocused)
                {
                    wasFocused = true;
                    WriteLog($"Roblox window focused: {client.Width}x{client.Height} at {client.X},{client.Y}");
                }

                double s = client.Height / 1440.0;   // UI scale relative to the 1440p screenshots

                try
                {
                    // ---- 1) the reeling minigame --------------------------------------------------------
                    Rectangle bar = Region(client, BarX0, BarY0, BarX1, BarY1);
                    int zl = 0, zr = 0;
                    double fx = double.NaN;
                    bool zoneFound = barGrab.Grab(bar) &&
                                     AnalyseBar(barGrab, client.Size, s, out zl, out zr, out fx);

                    if (zoneFound)
                    {
                        lastZoneSeen = now;
                        MarkActivity();

                        if (!double.IsNaN(fx))
                        {
                            // Estimate how fast the fish is moving so we can aim slightly ahead of it.
                            if (!double.IsNaN(lastFishX) && now > lastFishT && now - lastFishT < 250)
                            {
                                double instant = (fx - lastFishX) / (now - lastFishT);
                                velocity = 0.5 * velocity + 0.5 * instant;
                            }
                            else
                            {
                                velocity = 0;
                            }
                            lastFishX = fx;
                            lastFishT = now;

                            double predicted = fx + velocity * LeadMs;
                            double margin = Math.Max(3, 0.12 * (zr - zl));
                            bool inside = predicted >= zl + margin && predicted <= zr - margin;

                            if (!inside || now >= rearmAt) armed = true;

                            if (inside && armed && now >= nextPress && GetForegroundWindow() == hwnd)
                            {
                                Tap(ReelWithE ? ScanE : ScanB, 50);
                                _reels++;
                                MarkActivity();
                                armed = false;
                                rearmAt = now + 1500;
                                nextPress = now + 250;
                                WriteLog($"reel #{_reels}: fish {fx:F0}, zone {zl}-{zr}, speed {velocity * 1000:F0}px/s");
                                Announce();
                            }
                        }
                    }
                    else
                    {
                        lastFishX = double.NaN;
                        velocity = 0;
                        armed = true;

                        // ---- 2) optional: cast again when the "Cast" prompt is up ------------------------
                        bool minigameJustEnded = now - lastZoneSeen < 1500;
                        if (AutoCast && !minigameJustEnded && now >= nextPromptCheck)
                        {
                            nextPromptCheck = now + 350;

                            bool prompt = FindPrompt(promptGrab, client, out string promptDetail, out _, out double titleRatio);

                            // The same box says "Cast" when the line is in and "Reel in" while it is out waiting for a bite.
                            // Pressing the key on "Reel in" pulls the line back too early ("Too soon! You scared it off."),
                            // so we only ever cast when the title is the short word "Cast".
                            bool castPrompt = prompt && LooksLikeCast(titleRatio);

                            if (castPrompt != lastPromptSeen)
                            {
                                WriteLog(castPrompt ? "'Cast' prompt visible: " + promptDetail
                                       : prompt ? "prompt visible but it is not 'Cast' (line is out / waiting for a bite): " + promptDetail
                                       : "no prompt: " + promptDetail);
                                lastPromptSeen = castPrompt;
                            }

                            if (castPrompt && now >= nextCast && GetForegroundWindow() == hwnd)
                            {
                                Tap(CastWithE ? ScanE : ScanB, 80);
                                _casts++;
                                MarkActivity();
                                nextCast = now + 8000;   // generous: the prompt needs a moment to change to "Reel in"
                                WriteLog($"cast #{_casts} (key {(CastWithE ? "E" : "B")})");
                                Announce();
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException)
                {
                    // Screen grab failed (e.g. a locked screen or a UAC prompt). Back off and try again.
                    WriteLog("screen grab failed: " + ex.Message);
                    Thread.Sleep(500);
                }

                Thread.Sleep(4);
            }
        }
        finally
        {
            timeEndPeriod(1);
        }
    }

    void Announce() =>
        Log?.Invoke($"Auto-fish: {_reels} reel(s), {_casts} cast(s) so far. It only acts on the focused Roblox window; F8 stops it.");

    static void Tap(ushort scanCode, int holdMilliseconds)
    {
        AntiAfk.SendScanCode(scanCode, keyUp: false);
        Thread.Sleep(holdMilliseconds);
        AntiAfk.SendScanCode(scanCode, keyUp: true);
    }

    // ------------------------------------------------------------------ reading the screen

    /// <summary>
    /// Finds the gold zone (left/right edge) and the fish (centre) inside the grabbed strip.
    /// The zone is found from columns that contain enough gold pixels. The threshold is deliberately low,
    /// because when the fish sits inside the zone it covers part of the gold in those columns.
    /// </summary>
    static bool AnalyseBar(ScreenGrabber g, Size client, double s, out int zoneL, out int zoneR, out double fishX)
    {
        zoneL = zoneR = 0;
        fishX = double.NaN;

        int w = g.Width, h = g.Height, stride = g.Stride;
        byte[] p = g.Pixels;
        var goldInColumn = new int[w];
        long fishSum = 0;
        int fishCount = 0;

        for (int y = 0; y < h; y++)
        {
            int i = y * stride;
            for (int x = 0; x < w; x++, i += 4)
            {
                int blue = p[i], green = p[i + 1], red = p[i + 2];   // memory order is B, G, R, A

                if (Math.Abs(red - GoldR) <= 22 && Math.Abs(green - GoldG) <= 22 && Math.Abs(blue - GoldB) <= 26)
                {
                    goldInColumn[x]++;
                }
                else if (red >= 190 && green >= 85 && green <= 150 && blue <= 70)   // the orange fish
                {
                    fishSum += x;
                    fishCount++;
                }
            }
        }

        // Group neighbouring gold columns. Columns closer together than mergeGap belong to the same group, which
        // bridges the gap where the fish covers part of the zone. The zone is the widest group, so stray gold
        // specks elsewhere in the strip can't stretch it.
        int needPerColumn = Math.Max(4, (int)(0.006 * client.Height));
        int mergeGap = (int)(0.02 * client.Width);
        int bestFirst = -1, bestLast = -1;
        int groupFirst = -1, groupLast = -1;

        for (int x = 0; x < w; x++)
        {
            if (goldInColumn[x] < needPerColumn) continue;

            if (groupFirst >= 0 && x - groupLast <= mergeGap)
            {
                groupLast = x;
            }
            else
            {
                groupFirst = x;
                groupLast = x;
            }

            if (bestFirst < 0 || groupLast - groupFirst > bestLast - bestFirst)
            {
                bestFirst = groupFirst;
                bestLast = groupLast;
            }
        }
        if (bestFirst < 0) return false;

        int width = bestLast - bestFirst + 1;
        if (width < 0.008 * client.Width || width > 0.15 * client.Width) return false;   // not a plausible zone

        zoneL = bestFirst;
        zoneR = bestLast;
        if (fishCount >= Math.Max(20, (int)(60 * s * s))) fishX = (double)fishSum / fishCount;
        return true;
    }

    /// <summary>
    /// Finds the "Cast" prompt box. The game has used two looks for it (a thin light-blue frame, and, since a
    /// later update, an ornate gold frame). Either way the top and bottom edges show up as two long horizontal
    /// lines of the frame colour, roughly 70 px apart and lined up, around a dark panel. The size limits are
    /// generous so it still works if the UI is scaled differently from the screenshots the colours came from.
    /// </summary>
    static bool FindPrompt(ScreenGrabber g, Rectangle client, out string detail, out Rectangle box, out double titleRatio)
    {
        detail = "";
        box = Rectangle.Empty;
        titleRatio = double.NaN;

        Rectangle area = Region(client, PromptX0, PromptY0, PromptX1, PromptY1);
        if (!g.Grab(area))
        {
            detail = "couldn't grab the search area";
            return false;
        }

        int w = g.Width, h = g.Height, stride = g.Stride;
        byte[] p = g.Pixels;
        const int minRun = 100;     // pixels; a real box edge is about 200 px at 1440p
        var blueLines = new List<(int Y, int X, int Length)>();
        var goldLines = new List<(int Y, int X, int Length)>();
        long bluePixels = 0, goldPixels = 0;

        for (int y = 0; y < h; y++)
        {
            int i = y * stride;
            int blueBest = 0, blueCur = 0, blueStart = 0, blueBestStart = 0;
            int goldBest = 0, goldCur = 0, goldStart = 0, goldBestStart = 0;

            for (int x = 0; x < w; x++, i += 4)
            {
                int blue = p[i], green = p[i + 1], red = p[i + 2];

                // Older look: thin light-blue frame.
                if (Math.Abs(red - BorderR) <= 20 && Math.Abs(green - BorderG) <= 20 && Math.Abs(blue - BorderB) <= 20)
                {
                    bluePixels++;
                    if (blueCur == 0) blueStart = x;
                    blueCur++;
                    if (blueCur > blueBest) { blueBest = blueCur; blueBestStart = blueStart; }
                }
                else
                {
                    blueCur = 0;
                }

                // Newer look: ornate gold frame (warm, fairly bright, red > green > blue).
                if (red >= 150 && green >= 115 && blue >= 55 && red >= green && green >= blue &&
                    red - blue >= 55 && red - blue <= 140)
                {
                    goldPixels++;
                    if (goldCur == 0) goldStart = x;
                    goldCur++;
                    if (goldCur > goldBest) { goldBest = goldCur; goldBestStart = goldStart; }
                }
                else
                {
                    goldCur = 0;
                }
            }

            if (blueBest >= minRun) blueLines.Add((y, blueBestStart, blueBest));
            if (goldBest >= minRun) goldLines.Add((y, goldBestStart, goldBest));
        }

        if (FindFramePair(blueLines, p, stride, area, out box))
        {
            titleRatio = MeasureTitle(p, stride, w, h, box.X - area.X, box.Y - area.Y, box.Width, box.Height);
            detail = $"light-blue frame, about {box.Width}x{box.Height} px at {box.X - client.X},{box.Y - client.Y} in window coordinates, title width ratio {titleRatio:F2}";
            return true;
        }

        if (FindFramePair(goldLines, p, stride, area, out box))
        {
            titleRatio = MeasureTitle(p, stride, w, h, box.X - area.X, box.Y - area.Y, box.Width, box.Height);
            detail = $"gold frame, about {box.Width}x{box.Height} px at {box.X - client.X},{box.Y - client.Y} in window coordinates, title width ratio {titleRatio:F2}";
            return true;
        }

        detail = $"no prompt frame: {bluePixels} light-blue and {goldPixels} gold-coloured pixels, " +
                 $"{blueLines.Count} blue and {goldLines.Count} gold long horizontal line(s) in the search area";
        return false;
    }

    /// <summary>
    /// How wide the prompt's title word is, relative to the box height (0.0 - 1.0+). This tells "Cast" apart from
    /// "Reel in" without reading letters: measured on a recording, "Cast" comes out around 0.50-0.56 and
    /// "Reel in" around 0.82-0.88, with nothing in between. Returns NaN if no title text is found.
    /// </summary>
    static double MeasureTitle(byte[] p, int stride, int w, int h, int boxX, int boxY, int boxLength, int boxHeight)
    {
        // The title sits in the upper half of the panel, to the right of the key square.
        int y0 = Math.Max(0, boxY + (int)(0.18 * boxHeight));
        int y1 = Math.Min(h, boxY + (int)(0.50 * boxHeight));
        int x0 = Math.Max(0, boxX + (int)(0.22 * boxLength));
        int x1 = Math.Min(w, boxX + boxLength - (int)(0.05 * boxLength));
        int mergeGap = Math.Max(2, (int)(0.07 * boxLength));   // bridges the space inside "Reel in"

        int first = -1, last = -1;
        for (int x = x0; x < x1; x++)
        {
            bool hasText = false;
            for (int y = y0; y < y1; y++)
            {
                int i = y * stride + x * 4;
                if (Math.Min(p[i], Math.Min(p[i + 1], p[i + 2])) >= 150) { hasText = true; break; }   // cream/white text
            }

            if (!hasText) continue;

            if (first < 0) { first = x; last = x; }
            else if (x - last <= mergeGap) last = x;
            else break;   // a separate item further right: the first word is complete
        }

        return first < 0 ? double.NaN : (last - first + 1) / (double)boxHeight;
    }

    /// <summary>True when the measured title is the short word "Cast". Unknown or long titles ("Reel in") are not.</summary>
    static bool LooksLikeCast(double titleRatio) =>
        !double.IsNaN(titleRatio) && titleRatio >= 0.25 && titleRatio < 0.70;

    /// <summary>Looks for a top edge and a bottom edge: lined up, the right distance apart, around a dark interior.</summary>
    static bool FindFramePair(List<(int Y, int X, int Length)> lines, byte[] p, int stride, Rectangle area, out Rectangle box)
    {
        box = Rectangle.Empty;

        for (int a = 0; a < lines.Count; a++)
        {
            for (int c = a + 1; c < lines.Count; c++)
            {
                int gap = lines[c].Y - lines[a].Y;
                if (gap < 40 || gap > 140) continue;
                if (Math.Abs(lines[a].X - lines[c].X) > 10) continue;
                if (Math.Abs(lines[a].Length - lines[c].Length) > 20) continue;

                // The panel between the two edges is dark, which rules out thin decorative lines.
                int midY = (lines[a].Y + lines[c].Y) / 2;
                int fromX = lines[a].X + lines[a].Length * 2 / 5;
                int toX = lines[a].X + lines[a].Length * 4 / 5;
                long sum = 0;
                int samples = 0;
                for (int x = fromX; x < toX; x += 4)
                {
                    int i = midY * stride + x * 4;
                    sum += p[i] + p[i + 1] + p[i + 2];
                    samples += 3;
                }
                if (samples > 0 && sum / samples > 110) continue;

                box = new Rectangle(area.X + lines[a].X, area.Y + lines[a].Y, lines[a].Length, gap);
                return true;
            }
        }
        return false;
    }

    static Rectangle Region(Rectangle client, double x0, double y0, double x1, double y1) =>
        Rectangle.FromLTRB(
            client.Left + (int)(x0 * client.Width),
            client.Top + (int)(y0 * client.Height),
            client.Left + (int)(x1 * client.Width),
            client.Top + (int)(y1 * client.Height));

    /// <summary>The foreground window's drawable area in screen pixels, but only if it is a Roblox window.</summary>
    internal static bool TryGetClientArea(IntPtr hwnd, HashSet<int> robloxPids, out Rectangle client)
    {
        client = default;
        if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return false;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (!robloxPids.Contains((int)pid)) return false;

        if (!GetClientRect(hwnd, out RECT rect)) return false;
        var origin = new POINT { X = 0, Y = 0 };
        if (!ClientToScreen(hwnd, ref origin)) return false;

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width < 640 || height < 360) return false;

        client = new Rectangle(origin.X, origin.Y, width, height);
        return true;
    }

    // ------------------------------------------------------------------ troubleshooting snapshot

    /// <summary>
    /// Saves a screenshot of the focused Roblox window (with the search areas outlined) plus a text file that
    /// says what the detector sees. Press F9 while standing at the water or with the minigame on screen.
    /// Returns a short message for the status line.
    /// </summary>
    public static string SaveDebugSnapshot()
    {
        string result = "Debug snapshot failed.";
        var worker = new Thread(() => result = SnapshotCore()) { IsBackground = true, Name = "FluxFlow debug snapshot" };
        worker.Start();
        return worker.Join(10000) ? result : "Debug snapshot timed out.";
    }

    static string SnapshotCore()
    {
        try
        {
            // This thread lives for one snapshot only, so changing its DPI context affects nothing else.
            SetThreadDpiAwarenessContext(new IntPtr(-4));

            var pids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
            if (!TryGetClientArea(GetForegroundWindow(), pids, out Rectangle client))
                return "Debug snapshot: click into a Roblox window first, then press F9.";

            double s = client.Height / 1440.0;
            string dir = Path.Combine(AppPaths.DataDir, "debug");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            using var bmp = new Bitmap(client.Width, client.Height, PixelFormat.Format32bppArgb);
            using (var gfx = Graphics.FromImage(bmp))
                gfx.CopyFromScreen(client.X, client.Y, 0, 0, client.Size, CopyPixelOperation.SourceCopy);

            var report = new System.Text.StringBuilder();
            report.AppendLine($"FluxFlow debug snapshot {stamp}");
            report.AppendLine($"Roblox window: {client.Width}x{client.Height} at {client.X},{client.Y} (scale vs 1440p: {s:F2})");

            using var barGrab = new ScreenGrabber();
            Rectangle bar = Region(client, BarX0, BarY0, BarX1, BarY1);
            if (barGrab.Grab(bar) && AnalyseBar(barGrab, client.Size, s, out int zl, out int zr, out double fx))
            {
                report.AppendLine($"Minigame bar: gold zone x={zl}-{zr} (width {zr - zl + 1}), " +
                                  $"fish x={(double.IsNaN(fx) ? "not found" : fx.ToString("F0"))} (x is measured inside the strip)");
            }
            else
            {
                report.AppendLine("Minigame bar: no gold zone found in the bar strip.");
            }

            using var promptGrab = new ScreenGrabber();
            bool prompt = FindPrompt(promptGrab, client, out string detail, out Rectangle box, out double titleRatio);
            report.AppendLine("Prompt box: " + (prompt ? "FOUND - " : "not found - ") + detail);
            if (prompt)
                report.AppendLine("Title reads as: " + (LooksLikeCast(titleRatio) ? "'Cast' (auto-cast would press the key)" : "NOT 'Cast' - e.g. 'Reel in' (auto-cast will wait)"));

            // Outline what was searched: yellow = minigame strip, cyan = prompt search area, magenta = prompt found.
            using (var gfx = Graphics.FromImage(bmp))
            {
                using var yellow = new Pen(Color.Yellow, 3);
                using var cyan = new Pen(Color.Cyan, 3);
                using var magenta = new Pen(Color.Magenta, 4);

                gfx.DrawRectangle(yellow, bar.X - client.X, bar.Y - client.Y, bar.Width, bar.Height);
                Rectangle area = Region(client, PromptX0, PromptY0, PromptX1, PromptY1);
                gfx.DrawRectangle(cyan, area.X - client.X, area.Y - client.Y, area.Width, area.Height);
                if (prompt) gfx.DrawRectangle(magenta, box.X - client.X, box.Y - client.Y, box.Width, box.Height);
            }

            bmp.Save(Path.Combine(dir, $"debug_{stamp}.png"), ImageFormat.Png);
            File.WriteAllText(Path.Combine(dir, $"debug_{stamp}.txt"), report.ToString());
            WriteLog("debug snapshot saved: " + stamp);

            return $"Debug snapshot saved in {dir} (debug_{stamp}.png and .txt). Prompt: {(!prompt ? "NOT found" : LooksLikeCast(titleRatio) ? "found, reads 'Cast'" : "found, does not read 'Cast'")}.";
        }
        catch (Exception ex)
        {
            return "Debug snapshot failed: " + ex.Message;
        }
    }

    // ------------------------------------------------------------------ logging

    static readonly string LogPath = Path.Combine(AppPaths.DataDir, "autofish.log");

    /// <summary>Appends a line to %LOCALAPPDATA%\FluxFlow\autofish.log (kept small) to help tune timing.</summary>
    static void WriteLog(string line)
    {
        try
        {
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > 200_000) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {line}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break the feature.
        }
    }

    // ------------------------------------------------------------------ screen grabbing

    /// <summary>Copies a rectangle of the screen into a reusable byte buffer (BGRA, 4 bytes per pixel).</summary>
    sealed class ScreenGrabber : IDisposable
    {
        Bitmap? _bitmap;
        Graphics? _graphics;

        public byte[] Pixels { get; private set; } = Array.Empty<byte>();
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Stride { get; private set; }

        public bool Grab(Rectangle area)
        {
            if (area.Width <= 0 || area.Height <= 0) return false;

            if (_bitmap == null || _bitmap.Width != area.Width || _bitmap.Height != area.Height)
            {
                _graphics?.Dispose();
                _bitmap?.Dispose();
                _bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
                _graphics = Graphics.FromImage(_bitmap);
            }

            _graphics!.CopyFromScreen(area.X, area.Y, 0, 0, area.Size, CopyPixelOperation.SourceCopy);

            var data = _bitmap.LockBits(new Rectangle(0, 0, area.Width, area.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int length = Math.Abs(data.Stride) * area.Height;
                if (Pixels.Length != length) Pixels = new byte[length];
                Marshal.Copy(data.Scan0, Pixels, 0, length);
                Stride = data.Stride;
            }
            finally
            {
                _bitmap.UnlockBits(data);
            }

            Width = area.Width;
            Height = area.Height;
            return true;
        }

        public void Dispose()
        {
            _graphics?.Dispose();
            _bitmap?.Dispose();
        }
    }

    // ------------------------------------------------------------------ Windows API

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X, Y;
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
}
