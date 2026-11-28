namespace FluxFlow;

/// <summary>
/// The decision part of auto-walk. It gets what the pictures show (which way the character faces, which map pins are
/// around, which monster health bars are on screen) and says what to do for the next 80 ms: hold W or not, press the
/// left/right arrow key for how many milliseconds, jump, and whether the auto-attack may click. It knows nothing about
/// Windows, so it is tested with a pretend world (see the tests folder).
///
/// How it works:
///  - Turning: with the mouse if the camera follows it (Shift-Lock: much faster, a big turn in one step), else with the
///    arrow keys (Roblox turns those at one slow, fixed speed). How far the camera turns per mouse step or per second of
///    arrow key is learned at the start (a short test turn) and kept up to date while walking. To turn by X degrees it
///    moves the mouse or holds the key for X / rate, a little less than needed so it does not overshoot, and looks
///    again next tick (closed loop). "Turn units" below are mouse steps or arrow-key milliseconds.
///  - Route: the player's place on the route map comes from the minimap pins (see RouteMap). It steers towards the next
///    stop, walks only while roughly facing it, waits at the stop, then goes on. If a few seconds of walking do not
///    move the player, it is stuck: first it jumps, then backs off, turns and tries a way around.
///  - Hunting: monster bars on screen give the direction (left/right of the aim line) and distance (lower on the screen
///    is closer). It turns to put the monster ahead, walks up to it and opens the attack gate when it is close.
///    A monster behind the player shows low on the screen; it turns around until the monster is in front.
///    Without monsters in sight it follows the route, or with no route it looks around and wanders.
///  - Lava: when the game says "The lava burns!" it walks straight back out the way it came, and remembers where on the
///    map that was. The route then goes around the places it remembers (it learns the edge of a pool over a few laps).
///    A leg of the route that still meets lava 12 times has lava it cannot get around (a lake or a river): it walks
///    straight through to the next stop, as V1.5 did; on later laps the first lava on that leg means straight through. While
///    hunting, monsters in a direction that led into lava are left alone for a while. Either way it raises the alarm.
///  - Dash (optional): the game's dash key turns the character into a shadow for about 3 s that moves faster, then it
///    needs about 3 s to be ready again. It dashes on long walks to the next stop (not when the stop is close, so it
///    does not run past it) and when the lava warning shows. It remembers where the warning came on, and on later laps
///    dashes just before that place, so the shadow covers the crossing (and saves the dash for it). Never while going
///    for a monster, waiting at a stop or getting unstuck.
/// </summary>
sealed class WalkBrain
{
    public const int TickMs = 80;

    public sealed class Settings
    {
        public RouteMap? Map;
        public bool PingPong;                 // false: loop A B C A B C ...   true: A B C B A B C ...
        public double DwellSeconds = 3;       // wait this long at every stop
        public bool Hunt;                     // chase monsters that are seen
        public bool AttackAtStops = true;     // allow clicking while waiting at a stop, while a monster is near
        public bool AvoidLava;                // back out of lava and learn a way around (off: walk straight through, as V1.5)
        public bool Dash;                     // press the dash key (the game's shadow mode) on long walks and to cross lava
        public double DashEvery = 6;          // at most this often (s): the shadow lasts about 3 s, then about 3 s cooldown
        public bool TurnWithMouse;            // turn the camera with the mouse if it follows (tested at the start), else the arrow keys
        public bool KeepSprint;               // sprint is a toggle: press it when walking is clearly slower than usual (after dying)
        public float ReachPx = 4f;            // a stop counts as reached this close (minimap pixels)
        public float StopBarY = 625f;         // chase until the monster's bar is this low on screen (2560x1440 scale)
        public float AimX = 1230f;            // the screen x where something straight ahead of the character shows
        // Smart hunting: expected XP per second for going after this monster now, walking there included (null = not
        // known). Null here = smart hunting off: go for the nearest monster.
        public Func<MobFinder.Bar, double?>? Worth;
    }

    public sealed class Obs
    {
        public double Now;                    // seconds
        public bool HaveHeading;
        public double Heading;                // degrees, 0 = north, clockwise
        public IReadOnlyList<PointF> PinOffsets = Array.Empty<PointF>();   // map pins as offsets from the player
        public IReadOnlyList<MobFinder.Bar>? Bars;                         // null = the screen was not looked at this tick
        public bool InLava;                   // the game's "The lava burns!" warning is on screen (see LavaBanner)
    }

    public sealed class Cmd
    {
        public bool Forward, Back, Jump, AttackGate;
        public int TurnMs;                    // turn units: + hold RIGHT arrow this many ms (never more than TickMs), - LEFT;
                                              // with Mouse: move the mouse this many steps right (+) or left (-)
        public bool Mouse;                    // TurnMs is mouse steps, not arrow-key milliseconds
        public bool Sprint;                   // tap the sprint key (it toggles sprint)
        public bool Dash;                     // tap the dash key
        public string Status = "";
    }

    // ------------------------------------------------------------------ what the outside can look at
    public bool Calibrated, CalibrationFailed, Lost;
    public double TurnRate = 100;             // degrees per 1000 turn units: per second of RIGHT arrow, or per 1000 mouse steps right
                                              // (negative if it turns the other way)
    public bool TurnByMouse;                  // turning with the mouse (it follows the mouse), else with the arrow keys
    public PointF? Pos;
    public int WaypointIndex;                 // position in the route list of the stop we walk to
    public int Laps;
    public int StuckCount;
    public bool TargetSeen;
    public MobFinder.Bar? Target => TargetSeen ? target : null;   // the monster picked from what is on screen
    public MobFinder.Bar? Chasing;            // the monster we went after this step (null = not hunting this step)
    public int LavaHits;                      // how many times it walked into lava
    public int LavaGiveUps;                   // times it walked into lava and on through it (no way around found on that leg)

    /// <summary>
    /// Why lava keeps getting in the way ("" = it does not), so the walker raises the alarm (pause reason and stuck alert):
    /// in the last 4 minutes it walked straight through lava it found no way around on the route, or it walked into lava
    /// 3 times while hunting. Once is only shown; if it goes on, the stuck alert fires (after 5 minutes, by default).
    /// </summary>
    public string LavaTrouble =>
        now - lastGiveUpAt <= 240 ? $"it found no way around the lava on the way to stop {giveUpStop + 1}, so it walks straight through" :
        huntLavaTimes.Count(t => now - t <= 240) >= 3 ? "it keeps walking into lava while hunting" : "";

    /// <summary>Screen pixels until a monster is in reach (0 = in reach). One behind us still needs turning to.</summary>
    public float DistToReach(MobFinder.Bar b) => b.TopY > 900 ? 100f : Math.Max(0f, s.StopBarY - 120 - b.TopY);
    public string Status = "";

    readonly Settings s;
    readonly Random rng = new();

    // clock
    double now, lastNow = -1;

    // turn learning
    double calibH0;
    int calibTicks, calibPhase, calibAttempts, calibSpan = 4;
    double lastHeading = double.NaN;
    int accTurnMs;
    bool haveHeading;
    double heading;
    int lastForwardTicks;

    // position
    double lastFixTime = double.NaN, speed = 7.0;
    bool lastForward;

    // route
    int dir = 1, visited;
    double dwellUntil = -1;
    double lookedAround;                      // degrees turned while waiting at this stop (hunting looks around once)
    bool routeStarted;

    // stuck
    readonly List<(double t, PointF p)> trail = new();
    double fwdSince = -1;
    readonly Queue<Phase> recovery = new();
    Phase? curPhase;
    int phaseLeft;
    double lastRecovery = -100;
    int recoveryRound;

    // monsters
    MobFinder.Bar? target;
    double targetTime = -100;
    // How far right of straight ahead the target was when its bar was last seen (degrees), and how far the camera has
    // turned since (from the arrow key time it held, not the minimap arrow, which wobbles a degree or two). Bars are
    // looked for every second step only and the camera turns in between: on a step without a look, the target is
    // where it was seen minus the turn since, not still at the same spot on the screen.
    double targetYawSeen, turnedSinceSeen;
    double TargetYawNow => targetYawSeen - turnedSinceSeen;
    double headingSeen;                       // the minimap heading when the target was last seen
    double afterFight;                        // degrees still to look round after a fight before walking on (Hunt)
    int missedLooks;                          // looks in a row our monster was not found on
    bool pickedSame;                          // PickTarget picked the monster we were after (not another one)
    // A monster it cannot hurt (F9 walk log 28.11 12:08: 30 s hitting one whose health stayed at about 70%, out of reach).
    // "No harm since": fighting near monsters without progress since then. Progress: a monster's health went down (by
    // 15%: readings wobble 5-10%), or one being hit disappeared for good (a kill: Imps go from 100% to gone in one hit).
    // Not near a monster for 2 s, or walked off: no longer counting. After a while it steps closer, then leaves that way.
    double noHarmSince = -1, stepCloserUntil = -1;
    PointF? noHarmPos;
    float targetFirstHp;                      // the target's health when it was first picked (or last went down)
    double ignoreBearing, ignoreUntil = -100;
    PointF? ignorePos;
    const double NoHarmStepSeconds = 6, NoHarmLeaveSeconds = 10, NoHarmIgnoreSeconds = 30;
    // A monster behind: the way it turns to it (+1 right, -1 left, 0 = none yet), kept until the monster shows in front.
    // Right behind, its bar is near the middle of the screen and which side it is on flips with every small turn.
    int behindDir;
    double behindTurned;                      // degrees turned towards it so far
    double ignoreBehindUntil = -100;          // a full circle did not bring it in front: monsters behind are left alone
    double chaseSince = -1, chaseBestY = 0, chaseBestYTime;
    double lastNearTime = -100;
    double monsterNearAt = -100;              // last look that showed a monster near (close in front, or beside/behind)
    bool MonsterNear => now - monsterNearAt < 0.6;

    // wandering
    int wanderPhase, wanderTicks;

    // lava: places on the route map where it walked into lava, and which way round it went (+1 / -1, 0 = not decided)
    sealed class LavaSpot { public PointF P; public int Side; }
    readonly List<LavaSpot> lava = new();
    const double LavaClear = 6;               // stay this far (minimap px) from a remembered lava place
    // Lava hits on one leg of the route before it stops trying to go around. Learning the edge of a pool it can walk
    // around takes up to about 10 (pretend world); a lake or river across the leg would keep it stepping in for ever.
    const int LavaTries = 12;
    const int BackOutTicks = 10;              // one go of backing out of the lava
    bool wasInLava;
    int lavaBacks, lavaTurnSide = 1, detourSide;
    int legFrom = -1;                         // the stop it last reached (-1 = none yet): with WaypointIndex, the leg it is on
    int legLavaHits;                          // lava hits (not while chasing) since that stop
    bool throughLava;                         // no way around found: straight through to the next stop, as V1.5 did
    readonly HashSet<(int From, int To)> lavaLegs = new();   // legs where it found no way around: it walks straight through
    double lavaBackAt = -100;                 // when it last started backing out
    int fwdSinceBack;                         // ticks walked forward since then (the back-out's own moves not counted)
    double noChaseUntil = -100;
    // Directions that led into lava a moment ago (heading, until when), while hunting: monsters that way are left alone,
    // and looking around does not walk on that way.
    readonly List<(double Heading, double Until)> lavaWays = new();
    readonly Queue<double> huntLavaTimes = new();   // when it walked into lava while hunting (chasing or looking around)
    double lastGiveUpAt = -1000;
    int giveUpStop;                           // the stop it was walking to then
    readonly Queue<(double t, PointF p)> recentPos = new();

    // dash
    const double ShadowSeconds = 3;           // the game's dash (shadow mode) lasts about this long
    double lastDashAt = -100;
    readonly List<PointF> burnSpots = new();  // places on the route map where the lava warning came on (while Dash is on)
    bool wasWarned;
    (PointF From, PointF To, double Dist)? leg;   // set by FollowRoute while it walks towards a stop (this step)

    sealed record Phase(int Ticks, bool Fwd, bool Back, bool Jump, int TurnMsPerTick, string Name);

    public WalkBrain(Settings settings) { s = settings; }

    static double Norm(double d) { d %= 360; return d < 0 ? d + 360 : d; }
    static double AngDiff(double a, double b) { double d = (a - b) % 360; if (d > 180) d -= 360; if (d <= -180) d += 360; return d; }
    static double Dist(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    // With the mouse: at most this much turn in one step, when aiming and when turning on the spot to look around. In the
    // game a big mouse move in one go only partly arrives (F9 walk logs: about 0.27 degrees a step for small moves, 0.1
    // for 200-700 steps at once), so learning from big moves and correcting with small ones overshot every step. Kept
    // moderate, the moves count the same whatever their size (still about twice as fast as the arrow keys).
    const double MouseAimDeg = 15, MouseSweepDeg = 15;
    const double MouseGain = 0.7;             // turn this share of the way a step (the arrow keys: 0.85)
    const int MouseCalibSteps = 10;           // mouse steps per tick in the first test turn (x4 if the camera barely moved)

    int UnitsFor(double deg) => Math.Abs(TurnRate) < 1e-6 ? 0 : (int)Math.Round(Math.Abs(deg / TurnRate * 1000));
    /// <summary>Most turn units in one step.</summary>
    int MaxTurnUnits => TurnByMouse ? Math.Max(1, UnitsFor(MouseAimDeg)) : TickMs;
    /// <summary>Turn units of one step of turning on the spot (looking around, turning away), and the degrees that is.</summary>
    int SweepUnits => TurnByMouse ? Math.Max(1, UnitsFor(MouseSweepDeg)) : TickMs;
    double SweepDeg => Math.Max(1, Math.Abs(TurnRate) * SweepUnits / 1000.0);

    /// <summary>Turn units (arrow-key ms, or mouse steps) that turn the heading by <paramref name="deg"/> (positive = clockwise).</summary>
    int TurnFor(double deg, double gain = 0.85)
    {
        if (Math.Abs(TurnRate) < 1e-6) return 0;
        if (TurnByMouse && gain < 1) gain = Math.Min(gain, MouseGain);
        double units = deg / TurnRate * 1000 * gain;
        units = Math.Clamp(units, -MaxTurnUnits, MaxTurnUnits);
        if (TurnByMouse) return Math.Abs(units * TurnRate / 1000) < 0.75 ? 0 : (int)Math.Round(units);
        return Math.Abs(units) < 8 ? 0 : (int)Math.Round(units);
    }

    public Cmd Step(Obs o)
    {
        now = o.Now;
        double dt = lastNow < 0 ? TickMs / 1000.0 : Math.Max(0.001, now - lastNow);
        lastNow = now;
        var cmd = new Cmd();
        leg = null;
        bool chasedLastStep = Chasing != null;
        Chasing = null;

        // A long gap means we were not running (the game window was not in front): nothing moved in that time, so forget
        // what we were doing a moment ago instead of imagining it carried on.
        if (dt > 0.6)
        {
            lastForward = false;
            lastForwardTicks = 0;
            accTurnMs = 0;
            lastHeading = double.NaN;
            trail.Clear();
            fwdSince = -1;
            dt = TickMs / 1000.0;
        }

        haveHeading = o.HaveHeading;
        if (haveHeading) heading = Norm(o.Heading);

        // monsters seen (kept for a moment so one missed picture does not drop the target). Monsters the way that hunting
        // went into lava a moment ago are left alone: one standing across lava would pull it back in again and again.
        lavaWays.RemoveAll(w => now >= w.Until);
        while (huntLavaTimes.Count > 0 && now - huntLavaTimes.Peek() > 240) huntLavaTimes.Dequeue();
        if (o.Bars != null)
        {
            if (o.Bars.Any(b => b.TopY >= s.StopBarY - 120)) monsterNearAt = now;
            IReadOnlyList<MobFinder.Bar> bars = lavaWays.Count == 0 || !s.AvoidLava ? o.Bars : o.Bars.Where(b => !TowardLava(b)).ToList();
            if (now < ignoreBehindUntil) bars = bars.Where(b => b.TopY <= 900).ToList();
            if (now < ignoreUntil && (ignorePos == null || Pos == null || Dist(Pos.Value.X - ignorePos.Value.X, Pos.Value.Y - ignorePos.Value.Y) < 8))
                // (and any right behind or beside us: that is most likely it too, we stood right next to it)
                bars = bars.Where(b => b.TopY <= 900 && Math.Abs(AngDiff(Norm(heading + YawOf(b)), ignoreBearing)) > 20).ToList();
            if (bars.Count > 0)
            {
                // (null: our monster was not found on this look, but it was seen just now: keep going for it)
                if (PickTarget(bars) is MobFinder.Bar picked)
                {
                    missedLooks = 0;
                    if (target == null) afterFight = 0;   // a monster in sight: no more looking round for one
                    if (!pickedSame) targetFirstHp = picked.Hp;
                    else if (picked.Hp < targetFirstHp - 0.15f) { targetFirstHp = picked.Hp; NoHarmProgress(); }
                    target = picked; targetTime = now; targetYawSeen = YawOf(picked); turnedSinceSeen = 0; headingSeen = heading;
                }
            }
            else if (o.Bars.Count > 0 || now - targetTime > 0.8)
            {
                if (target is MobFinder.Bar gone && gone.TopY >= s.StopBarY - 120 && gone.TopY <= 900 && now - targetTime > 0.3) NoHarmProgress();
                target = null;
            }
        }
        TargetSeen = target != null && now - targetTime <= 0.8;

        if (!haveHeading)
        {
            cmd.Status = Status = "Cannot read the arrow on the minimap (window should be 2560x1440 and Shift-Lock on)";
            Finish(cmd);
            return cmd;
        }

        LearnTurn();

        // ---- 1. learn how fast the camera turns (first thing, standing still)
        if (!Calibrated && !CalibrationFailed)
        {
            Calibrate(cmd);
            Finish(cmd);
            return cmd;
        }
        if (CalibrationFailed)
        {
            cmd.Status = Status = "The camera does not turn with the arrow keys (is Shift-Lock on and the game window in front?)";
            Finish(cmd);
            return cmd;
        }

        // ---- 2. where are we on the route map
        UpdatePosition(o, dt);
        if (Pos.HasValue && !Lost)
        {
            recentPos.Enqueue((now, Pos.Value));
            while (recentPos.Count > 0 && now - recentPos.Peek().t > 1.0) recentPos.Dequeue();
        }
        else recentPos.Clear();

        if (noHarmSince >= 0 && (now - lastNearTime > 2 ||
            (noHarmPos is PointF np && Pos is PointF pp && Dist(pp.X - np.X, pp.Y - np.Y) > 6))) NoHarmProgress();
        bool chasing = s.Hunt && TargetSeen && target != null && now >= noChaseUntil;
        if (!chasing) behindDir = 0;
        bool haveRoute = s.Map != null && s.Map.Route.Count > 0;

        // ---- lava: the game's warning is on screen. Back out (again, if one go was not enough).
        // With AvoidLava off the warning is ignored and it walks straight through, as V1.5 did: where a route has to
        // cross lava, backing out and trying again costs far more health than running across.
        bool inLava = s.AvoidLava && o.InLava;
        if (inLava && !wasInLava) MeetLava(haveRoute, chasedLastStep);
        else if (inLava && !throughLava && curPhase == null && recovery.Count == 0)
        {
            // Still on screen after backing out. The warning may stay up a moment after leaving the lava, so this goes by
            // time: walked forward again about as far as it backed out = it may be back in (a new hit); otherwise back out
            // once more only if the warning stays up well past the back-out.
            if (fwdSinceBack >= 6) MeetLava(haveRoute, chasedLastStep);
            else if (now - lavaBackAt > BackOutTicks * TickMs / 1000.0 + 0.5 && lavaBacks < 3) BackOutOfLava(haveRoute);
        }
        wasInLava = inLava;

        // ---- 3. what to do

        if (curPhase == null && recovery.Count > 0)
        {
            curPhase = recovery.Dequeue();
            phaseLeft = curPhase.Ticks;
        }
        bool lavaMove = false;
        if (curPhase != null)
        {
            DoPhase(cmd, curPhase);
            lavaMove = curPhase.Name.Contains("lava");
            cmd.Status = Status = (lavaMove ? "Lava! " : "Stuck: ") + curPhase.Name;
            if (--phaseLeft <= 0) curPhase = null;
        }
        else if (chasing)
        {
            Chase(cmd);
            if (now - lastNearTime < 0.3) afterFight = 360;      // fighting: when it is over, look round for the next one
        }
        else if (s.Hunt && afterFight > 0)
        {
            // The monster is gone (killed). Others are often right next to us: look round once before walking on.
            chaseSince = -1;
            cmd.TurnMs = SweepUnits;
            afterFight -= SweepDeg;
            cmd.Status = Status = "Looking round for the next monster";
        }
        else if (haveRoute)
        {
            chaseSince = -1;
            FollowRoute(cmd);
        }
        else if (s.Hunt)
        {
            chaseSince = -1;
            Wander(cmd);
        }
        else
        {
            cmd.Status = Status = "Nothing to do: set up a route or turn on Hunt";
        }

        DetectStuck(cmd);
        if (s.Dash) Dash(cmd, o);
        if (s.KeepSprint) KeepSprint(cmd);
        if (cmd.Forward && !lavaMove) fwdSinceBack++;
        Finish(cmd);
        return cmd;
    }

    void Finish(Cmd cmd)
    {
        cmd.Mouse = cmd.TurnMs != 0 && (TurnByMouse || mouseTesting);
        accTurnMs += cmd.TurnMs;
        turnedSinceSeen += cmd.TurnMs * TurnRate / 1000.0;
        lastForward = cmd.Forward;
        lastForwardTicks = cmd.Forward ? lastForwardTicks + 1 : 0;
        if (cmd.Status.Length == 0) cmd.Status = Status;
        Status = cmd.Status;
    }

    // ------------------------------------------------------------------ turn speed
    void LearnTurn()
    {
        if (double.IsNaN(lastHeading)) { lastHeading = heading; accTurnMs = 0; return; }
        // about 6 degrees turned with the arrow keys; with the mouse 20 (the minimap arrow reads a few degrees off now and
        // then: small turns read as turning more than they did, and pushed the number up)
        if (!Calibrated || (TurnByMouse ? Math.Abs(accTurnMs * TurnRate / 1000) < 20 : Math.Abs(accTurnMs) < 60)) return;
        double delta = AngDiff(heading, lastHeading);
        if (Math.Abs(delta) >= (TurnByMouse ? 10 : 4))
        {
            double obs = delta / accTurnMs * 1000;
            if (Math.Sign(obs) == Math.Sign(TurnRate) && Math.Abs(obs) > Math.Abs(TurnRate) * 0.4 && Math.Abs(obs) < Math.Abs(TurnRate) * 2.5)
                TurnRate += (obs - TurnRate) * 0.12;
        }
        lastHeading = heading;
        accTurnMs = 0;
    }

    bool mouseTesting;                        // the test turns are with the mouse (TurnWithMouse, until it is ruled out)
    bool mouseTested;                         // the camera did not follow the mouse: the arrow keys
    int keySpan = 4;                          // first test turn with the arrow keys: this many ticks of RIGHT
    int mouseSteps = MouseCalibSteps;         // first test turn with the mouse: this many steps a tick, for 4 ticks
    int calibStep;                            // turn units a tick in the test turn going on
    bool refining;                            // the second, bigger test turn (about 90 degrees) going on
    bool turningBack;                         // measured: turning back to face where it faced before the test
    double calibStart = double.NaN;           // the heading before the test turns

    /// <summary>
    /// The test turn at the start. First a small one: did the camera turn at all, and roughly how fast? Then a bigger one
    /// of about 90 degrees for a good number (the minimap arrow wobbles a degree or two, a lot on a small turn). If the
    /// bigger one turns much less than expected, the first was a wobble: try again. With TurnWithMouse it tries the mouse
    /// first; if the camera does not follow it, the arrow keys.
    /// </summary>
    void Calibrate(Cmd cmd)
    {
        mouseTesting = s.TurnWithMouse && !mouseTested;
        cmd.Status = mouseTesting ? "Testing how far the camera turns with the mouse..." : "Testing how fast the camera turns...";
        if (double.IsNaN(calibStart)) calibStart = heading;
        if (turningBack)
        {
            double err = AngDiff(calibStart, heading);
            if (Math.Abs(err) <= 6)
            {
                turningBack = false;
                Calibrated = true;
                lastHeading = heading;
                accTurnMs = 0;
                return;
            }
            cmd.TurnMs = TurnFor(err, 1.0);
            if (cmd.TurnMs == 0) cmd.TurnMs = Math.Sign(err) * Math.Sign(TurnRate) * Math.Max(1, UnitsFor(Math.Abs(err)));
            return;
        }
        if (calibPhase == 0)
        {
            if (!refining) { calibSpan = mouseTesting ? 4 : keySpan; calibStep = mouseTesting ? mouseSteps : TickMs; }
            calibH0 = heading;
            calibPhase = 1;
            calibTicks = 0;
        }
        if (calibPhase == 1)
        {
            if (calibTicks < calibSpan)
            {
                cmd.TurnMs = calibStep;
                calibTicks++;
                return;
            }
            calibPhase = 2;   // one quiet tick to let the camera settle
            return;
        }
        // measure
        double delta = AngDiff(heading, calibH0);
        double units = (double)calibSpan * calibStep;
        calibPhase = 0;
        if (refining)
        {
            refining = false;
            double rate = delta / units * 1000;
            if (Math.Abs(delta) >= 30 && Math.Sign(rate) == Math.Sign(TurnRate)) { TurnRate = rate; CalibrationDone(); }
            else CalibrationRetry();
            return;
        }
        // (the mouse needs a clear turn: a wobble of the minimap arrow must not pass for "the camera follows the mouse")
        if (Math.Abs(delta) >= (mouseTesting ? 12 : 6))
        {
            TurnRate = delta / units * 1000;
            if (Math.Abs(delta) >= 60) { CalibrationDone(); return; }   // already a big turn: a good number
            refining = true;
            int total = UnitsFor(90);
            // (the mouse in moves of at most MouseAimDeg, as it will turn later: big moves in one go count for less)
            calibSpan = Math.Max(4, (int)Math.Ceiling(total / (double)(mouseTesting ? Math.Max(1, UnitsFor(MouseAimDeg)) : TickMs)));
            calibStep = mouseTesting ? Math.Max(1, (int)Math.Round(total / (double)calibSpan)) : TickMs;
            return;
        }
        CalibrationRetry();
    }

    void CalibrationDone()
    {
        TurnByMouse = mouseTesting;
        mouseTesting = false;
        turningBack = true;       // then Calibrated (see Calibrate)
    }

    void CalibrationRetry()
    {
        calibAttempts++;
        if (mouseTesting)
        {
            // the camera (barely) moved: more mouse steps. After 3 tries it does not follow the mouse: the arrow keys.
            mouseSteps *= 4;
            if (calibAttempts >= 3) { mouseTested = true; mouseTesting = false; calibAttempts = 0; }
            return;
        }
        if (calibAttempts >= 3) { CalibrationFailed = true; return; }
        keySpan *= 2;
    }

    // ------------------------------------------------------------------ where are we
    void UpdatePosition(Obs o, double dt)
    {
        RouteMap? map = s.Map;
        if (map != null && map.Pins.Count > 0 && o.PinOffsets.Count > 0)
        {
            RouteMap.Fix? fix = map.Localize(o.PinOffsets, Pos);
            if (fix != null)
            {
                PointF np = fix.Value.Pos;
                if (Pos.HasValue && lastForward && lastForwardTicks > 2)
                {
                    double v = Dist(np.X - Pos.Value.X, np.Y - Pos.Value.Y) / dt;
                    // (not in the dash's shadow: it moves faster then, and that is not the walking speed)
                    if (v > 2 && v < 16 && now - lastDashAt > ShadowSeconds + 0.3) speed += (v - speed) * 0.03;
                }
                Pos = np;
                lastFixTime = now;
                Lost = false;
                return;
            }
        }
        // no fix: carry on from the last place by dead reckoning
        if (Pos.HasValue && lastForward)
        {
            double h = heading * Math.PI / 180;
            Pos = new PointF((float)(Pos.Value.X + Math.Sin(h) * speed * dt), (float)(Pos.Value.Y - Math.Cos(h) * speed * dt));
        }
        double sinceFix = double.IsNaN(lastFixTime) ? (routeStarted ? 1e9 : 0) : now - lastFixTime;
        if (double.IsNaN(lastFixTime) && s.Map != null && s.Map.Route.Count > 0)
        {
            if (startedAt < 0) startedAt = now;
            sinceFix = now - startedAt;
        }
        if (s.Map != null && s.Map.Route.Count > 0 && sinceFix > 12) Lost = true;
    }
    double startedAt = -1;

    // ------------------------------------------------------------------ the route
    void FollowRoute(Cmd cmd)
    {
        RouteMap map = s.Map!;
        if (Lost || !Pos.HasValue)
        {
            cmd.Status = Status = Lost ? "Lost: no route marker seen for a while. Stopped." : "Looking for the route markers...";
            return;
        }
        PointF pos = Pos.Value;

        if (!routeStarted)
        {
            routeStarted = true;
            double best = double.MaxValue;
            for (int i = 0; i < map.Route.Count; i++)
            {
                PointF p = map.Pins[map.Route[i]];
                double d = Dist(p.X - pos.X, p.Y - pos.Y);
                if (d < best) { best = d; WaypointIndex = i; }
            }
        }
        WaypointIndex = Math.Clamp(WaypointIndex, 0, map.Route.Count - 1);
        PointF target = map.Pins[map.Route[WaypointIndex]];
        double dx = target.X - pos.X, dy = target.Y - pos.Y;
        double dist = Dist(dx, dy);

        if (dwellUntil >= 0)
        {
            cmd.AttackGate = s.AttackAtStops && MonsterNear;   // only with a monster near, not all the time at every stop
            cmd.Status = Status = $"Waiting at stop {WaypointIndex + 1} of {map.Route.Count}";
            if (s.Hunt && lookedAround < 360)
            {
                // Hunting: look all the way round while waiting, so monsters beside and behind the stop show up (they
                // are chased as soon as they are seen). It waits until the circle is done.
                cmd.TurnMs = SweepUnits;
                lookedAround += SweepDeg;
                cmd.Status = Status += ": looking around";
                if (now >= dwellUntil) dwellUntil = now + TickMs / 1000.0;
            }
            if (now >= dwellUntil)
            {
                dwellUntil = -1;
                visited++;
                Laps = visited / map.Route.Count;
                Advance(map.Route.Count);
            }
            return;
        }

        if (dist <= s.ReachPx)
        {
            legFrom = WaypointIndex;    // a new leg starts here: go around lava again, unless it is a leg known for it
            legLavaHits = 0;
            throughLava = false;
            dwellUntil = now + Math.Max(0.1, s.DwellSeconds);
            lookedAround = 0;
            cmd.AttackGate = s.AttackAtStops && MonsterNear;   // only with a monster near, not all the time at every stop
            cmd.Status = Status = $"Reached stop {WaypointIndex + 1} of {map.Route.Count}";
            return;
        }

        leg = (pos, target, dist);
        PointF aim = s.AvoidLava ? AroundLava(pos, target) : target;
        double desired = Norm(Math.Atan2(aim.X - pos.X, -(aim.Y - pos.Y)) * 180 / Math.PI);
        SteerTo(cmd, desired, 30);
        cmd.Status = Status = throughLava
            ? $"Lava! No way around it found: walking straight through to stop {WaypointIndex + 1} of {map.Route.Count}"
            : $"Walking to stop {WaypointIndex + 1} of {map.Route.Count} ({dist:0} px away)" + (detourSide != 0 ? ", around lava" : "");
    }

    void NoHarmProgress() { noHarmSince = -1; stepCloserUntil = -1; }

    // ------------------------------------------------------------------ sprint
    // 28.11: killed at 5 am, you come back on the same spot but with sprint off (and the weapon put away): it walked on
    // slowly for hours. Sprint is a toggle, so it is only pressed when walking straight has been clearly slower than usual
    // (under 70%) for 4 s in a row, and then checked: no faster afterwards (slowed by something else) = press again to
    // undo, learn the usual speed again and leave it for 3 minutes.
    readonly List<double> walkSpeeds = new();     // usual walking speeds, one a second while walking straight (last 240)
    readonly Queue<(double t, PointF p)> straightWalk = new();
    readonly List<double> afterSprintPress = new();
    int slowSeconds;
    double straightTurned;                        // degrees turned since the straight stretch began
    double sprintPressedAt = -1, sprintPauseUntil = -100;
    public int SprintPresses;
    public int SpeedSamples => walkSpeeds.Count;

    double UsualSpeed()
    {
        if (walkSpeeds.Count < 15) return 0;
        var sorted = walkSpeeds.OrderBy(v => v).ToList();
        return sorted[(int)(sorted.Count * 0.7)];
    }

    void KeepSprint(Cmd cmd)
    {
        // (small steering corrections are fine: under 20 degrees in all over the second)
        double turned = Math.Abs(cmd.TurnMs * TurnRate / 1000);
        bool walking = cmd.Forward && !cmd.Back && turned < 10 && Pos.HasValue && !Lost &&
                       now - lastDashAt > ShadowSeconds + 0.5 && curPhase == null && recovery.Count == 0;
        if (walking && straightWalk.Count > 0) straightTurned += turned;
        if (!walking || straightTurned > 20) { straightWalk.Clear(); straightTurned = 0; if (!walking) return; }
        straightWalk.Enqueue((now, Pos!.Value));
        var first = straightWalk.Peek();
        if (now - first.t < 1.0) return;
        double v = Dist(Pos.Value.X - first.p.X, Pos.Value.Y - first.p.Y) / (now - first.t);
        straightWalk.Clear();
        straightTurned = 0;
        straightWalk.Enqueue((now, Pos.Value));
        if (v < 0.5) return;                       // not moving: stuck, not slow

        if (sprintPressedAt >= 0)
        {
            afterSprintPress.Add(v);
            if (now - sprintPressedAt < 2.5 || afterSprintPress.Count < 2) return;
            double after = afterSprintPress.Average(), usualNow = UsualSpeed();
            if (after < usualNow * 0.85)
            {
                cmd.Sprint = true;                 // no faster: undo the press
                SprintPresses++;
                sprintPauseUntil = now + 180;
                walkSpeeds.Clear();
                if (cmd.Status.Length > 0) cmd.Status += " (slow, but sprint did not help: undone)";
            }
            else if (cmd.Status.Length > 0) cmd.Status += " (sprint back on)";
            sprintPressedAt = -1;
            afterSprintPress.Clear();
            return;
        }

        double usual = UsualSpeed();
        if (usual > 0 && v < usual * 0.7) slowSeconds++;
        else
        {
            slowSeconds = 0;
            walkSpeeds.Add(v);
            if (walkSpeeds.Count > 240) walkSpeeds.RemoveAt(0);
        }
        if (usual > 0 && slowSeconds >= 4 && now >= sprintPauseUntil)
        {
            cmd.Sprint = true;
            SprintPresses++;
            sprintPressedAt = now;
            slowSeconds = 0;
            afterSprintPress.Clear();
            if (cmd.Status.Length > 0) cmd.Status += " (walking slowly: pressing sprint)";
        }
    }

    // ------------------------------------------------------------------ F9 walk log
    /// <summary>The first line of the F9 walk log: how it turns, and the screen settings.</summary>
    public string LogHeader() =>
        $"turning with the {(TurnByMouse ? "mouse" : "arrow keys")}: {TurnRate / 1000:0.####} deg per {(TurnByMouse ? "mouse step" : "ms of RIGHT arrow")}" +
        $", test turn {(Calibrated ? "done" : CalibrationFailed ? "FAILED" : "not done")}; aim x {s.AimX:0}, close at bar y {s.StopBarY:0}" +
        $"; hunt {(s.Hunt ? "on" : "off")}, attack at stops {(s.AttackAtStops ? "on" : "off")}, dash {(s.Dash ? "on" : "off")}";

    /// <summary>
    /// One line of the F9 walk log for a step: what it saw (heading, place, monster bars on a look), what it picked and
    /// what it did. The walker keeps the last 30 s of these; F9 saves them, to see what went wrong in the game.
    /// </summary>
    public string LogLine(Obs o, Cmd c)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(o.Now.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        sb.Append(o.HaveHeading ? $" head {o.Heading:0}" : " head ?");
        sb.Append(Pos is PointF p ? $" at ({p.X:0.0},{p.Y:0.0})" : " at ?");
        if (Lost) sb.Append(" LOST");
        if (o.Bars != null)
            sb.Append(o.Bars.Count == 0 ? " | bars none" : " | bars " + string.Join(" ", o.Bars.Select(b => $"({b.CenterX:0},{b.TopY:0} {b.Hp * 100:0}%)")));
        sb.Append(Chasing is MobFinder.Bar t ? $" | target ({t.CenterX:0},{t.TopY:0} {t.Hp * 100:0}%) yaw {TargetYawNow:0}" : " | target none");
        if (c.TurnMs != 0) sb.Append($" | turn {c.TurnMs * TurnRate / 1000:0.#} deg ({c.TurnMs} {(c.Mouse ? "mouse" : "ms")})");
        if (c.Forward) sb.Append(" W");
        if (c.Back) sb.Append(" S");
        if (c.Jump) sb.Append(" jump");
        if (c.Dash) sb.Append(" dash");
        if (c.AttackGate) sb.Append(" click");
        if (o.InLava) sb.Append(" LAVA");
        sb.Append(" | ").Append(c.Status);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ dash
    void Dash(Cmd cmd, Obs o)
    {
        bool warnedNow = o.InLava && !wasWarned;
        wasWarned = o.InLava;
        if (warnedNow && Pos.HasValue && !Lost && !burnSpots.Any(p => Dist(p.X - Pos.Value.X, p.Y - Pos.Value.Y) < 2))
        {
            burnSpots.Add(Pos.Value);
            if (burnSpots.Count > 200) burnSpots.RemoveAt(0);
        }

        bool ready = now - lastDashAt >= Math.Max(ShadowSeconds, s.DashEvery);
        if (ready && cmd.Forward && !cmd.Back && curPhase == null && recovery.Count == 0 && Chasing == null && dwellUntil < 0)
        {
            bool go = o.InLava;                               // burning now: dash through the rest of it
            if (!go && leg is var (from, to, dist))
            {
                double? ahead = s.AvoidLava && !throughLava ? null : LavaAhead(from, to, dist);
                if (ahead is double a && a <= speed * 0.6) go = true;               // just before lava it met here before
                else if (ahead is double b && b < speed * s.DashEvery * 1.5) go = false;   // keep the dash for that lava
                else go = dist > speed * ShadowSeconds * 2;   // a long way to the stop: the shadow will not run past it
            }
            if (go) { cmd.Dash = true; lastDashAt = now; }
        }
        if (now - lastDashAt < ShadowSeconds && cmd.Status.Length > 0) cmd.Status += " (dashing)";
    }

    /// <summary>How far along the way from <paramref name="from"/> to the stop the first remembered lava place is (null = none in the way).</summary>
    double? LavaAhead(PointF from, PointF to, double dist)
    {
        if (burnSpots.Count == 0 || dist < 1) return null;
        double ux = (to.X - from.X) / dist, uy = (to.Y - from.Y) / dist;
        double? best = null;
        foreach (PointF p in burnSpots)
        {
            double ax = p.X - from.X, ay = p.Y - from.Y, along = ax * ux + ay * uy, side = Math.Abs(-ax * uy + ay * ux);
            if (along >= -1 && along <= dist && side < 4 && (best == null || along < best)) best = along;
        }
        return best;
    }

    // ------------------------------------------------------------------ lava
    void MeetLava(bool haveRoute, bool chasing)
    {
        LavaHits++;
        lavaBacks = 0;
        noChaseUntil = now + 5;     // a monster standing in the lava is not worth it
        string why = "";
        if (chasing || !haveRoute)
        {
            // Hunting led into lava: leave the monsters that way alone for a while (one standing across the lava would
            // pull it back in after every back-out), and do not walk on that way when looking around.
            lavaWays.Add((heading, now + 30));
            huntLavaTimes.Enqueue(now);
            if (s.Hunt) why = ", and leaving the monsters that way alone for 30 s";
        }
        else if (!throughLava && ++legLavaHits >= (lavaLegs.Contains((legFrom, WaypointIndex)) ? 1 : LavaTries))
        {
            // It keeps walking into lava on this leg and has found no way around (a lava lake or river across the route).
            // Rather than stepping in and out all night: no more backing out or going around until the next stop is
            // reached, it walks straight through as V1.5 did. The leg is remembered: next time round it still goes
            // around what it knows, but the first lava on that leg means straight through.
            throughLava = true;
            lavaLegs.Add((legFrom, WaypointIndex));
        }
        if (throughLava)
        {
            // walking straight through: the walker raises the alarm (see LavaTrouble)
            LavaGiveUps++;
            lastGiveUpAt = now;
            giveUpStop = WaypointIndex;
            return;
        }
        if (Pos.HasValue && !Lost)
        {
            // the lava is where we are and goes on ahead (the way we were walking)
            PointF p = Pos.Value;
            double ux, uy;
            PointF from = recentPos.Count > 0 ? recentPos.Peek().p : p;
            double moved = Dist(p.X - from.X, p.Y - from.Y);
            if (moved > 0.8) { ux = (p.X - from.X) / moved; uy = (p.Y - from.Y) / moved; }
            else { double h = heading * Math.PI / 180; ux = Math.Sin(h); uy = -Math.Cos(h); }
            // Back at a place it already knew while going round it on one side: that side is lava too. Try the other.
            int side = detourSide;
            if (side != 0 && lava.Any(l => l.Side == side && Dist(l.P.X - p.X, l.P.Y - p.Y) < 3))
            {
                side = -side;
                foreach (LavaSpot l in lava)
                    if (Dist(l.P.X - p.X, l.P.Y - p.Y) < 25) l.Side = side;
            }
            foreach (double ahead in new[] { 0.0, 4.0, 8.0 })
                lava.Add(new LavaSpot { P = new PointF((float)(p.X + ux * ahead), (float)(p.Y + uy * ahead)), Side = side });
            if (lava.Count > 300) lava.RemoveRange(0, lava.Count - 300);
        }
        BackOutOfLava(haveRoute, why);
    }

    void BackOutOfLava(bool haveRoute, string why = "")
    {
        lavaBacks++;
        lavaBackAt = now;
        fwdSinceBack = 0;
        recovery.Clear();
        curPhase = null;
        recovery.Enqueue(new Phase(BackOutTicks, false, true, false, 0, "backing out of the lava" + why));
        if (!haveRoute || !Pos.HasValue || Lost)
        {
            // no map to plan a way round: turn away and walk on, the other way each time. 150 degrees, so it always walks
            // off within 30 degrees of straight back (100 could point it back into a long strip it met at a slant).
            lavaTurnSide = -lavaTurnSide;
            int dirKey = Math.Sign(TurnRate) == 0 ? 1 : Math.Sign(TurnRate);
            recovery.Enqueue(new Phase((int)Math.Ceiling(150 / SweepDeg), false, false, false, lavaTurnSide * dirKey * SweepUnits, "turning away from the lava"));
            recovery.Enqueue(new Phase(15, true, false, false, 0, "walking away from the lava"));
        }
    }

    /// <summary>
    /// Where to head for on the way from pos to the stop: the stop itself, or a point beside the first remembered lava
    /// place that is in the way, far enough to the side to pass every lava place in the way on that side.
    /// </summary>
    PointF AroundLava(PointF pos, PointF goal)
    {
        detourSide = 0;
        double gx = goal.X - pos.X, gy = goal.Y - pos.Y, len = Dist(gx, gy);
        if (throughLava || lava.Count == 0 || len < 1) return goal;
        double ux = gx / len, uy = gy / len, nx = -uy, ny = ux;     // along the way, and across it

        bool any = false;
        double first = double.MaxValue, needPlus = 0, needMinus = 0;
        int votes = 0;
        foreach (LavaSpot spot in lava)
        {
            double hx = spot.P.X - pos.X, hy = spot.P.Y - pos.Y;
            double along = hx * ux + hy * uy, across = hx * nx + hy * ny;
            if (along < -1 || along > len || Math.Abs(across) >= LavaClear) continue;
            if (Dist(spot.P.X - goal.X, spot.P.Y - goal.Y) < 4) continue;   // lava right at the stop: nothing to do about it
            any = true;
            first = Math.Min(first, along);
            votes += spot.Side;
            needPlus = Math.Max(needPlus, across + LavaClear + 2);
            needMinus = Math.Max(needMinus, -across + LavaClear + 2);
        }
        if (!any) return goal;
        int side = votes > 0 ? 1 : votes < 0 ? -1 : needPlus <= needMinus ? 1 : -1;
        double off = side > 0 ? needPlus : needMinus;
        double a = Math.Max(first, 2);
        detourSide = side;
        return new PointF((float)(pos.X + ux * a + nx * side * off), (float)(pos.Y + uy * a + ny * side * off));
    }

    void Advance(int count)
    {
        if (count <= 1) return;
        if (s.PingPong)
        {
            int next = WaypointIndex + dir;
            if (next < 0 || next >= count) { dir = -dir; next = WaypointIndex + dir; }
            WaypointIndex = next;
        }
        else WaypointIndex = (WaypointIndex + 1) % count;
    }

    /// <summary>Turn towards a compass direction and walk if roughly facing it.</summary>
    void SteerTo(Cmd cmd, double desired, double walkWithin)
    {
        double err = AngDiff(desired, heading);
        // (with the mouse not for under 4 degrees: the minimap arrow reads a few degrees off now and then)
        cmd.TurnMs = Math.Abs(err) > (TurnByMouse ? 4 : 3) ? TurnFor(err) : 0;
        cmd.Forward = Math.Abs(err) <= walkWithin;
    }

    // ------------------------------------------------------------------ monsters
    /// <summary>
    /// The monster to go for, from the bars of this look. Null: keep the one we are after, as it is (its bar was not found
    /// on this look; in the game that happens now and then, with damage numbers, hit effects or the player's title over
    /// it). Taking another monster the moment our own was missed made it flip between monsters.
    /// </summary>
    MobFinder.Bar? PickTarget(IReadOnlyList<MobFinder.Bar> bars)
    {
        pickedSame = false;
        // Real bars are never this high on screen; ignore anything above it.
        var cands = bars.Where(b => b.TopY >= 150).ToList();
        if (cands.Count == 0) cands = bars.ToList();

        // closest one in front (lowest on screen, but not "below the player"), else the one behind
        MobFinder.Bar? best = null;
        foreach (var b in cands)
            if (b.TopY <= 900 && (best == null || b.TopY > best.Value.TopY)) best = b;
        MobFinder.Bar fresh = best ?? cands.OrderByDescending(b => b.TopY).First();

        // Smart hunting: the monster with the best expected XP per second (the walk there is counted in, see MobBook).
        // While nothing is known it is the nearest one, as without smart hunting.
        double? bestKnown = null;
        Func<MobFinder.Bar, double>? score = null;
        if (s.Worth != null)
        {
            foreach (var b in cands)
                if (s.Worth(b) is double r && (bestKnown == null || r > bestKnown)) bestKnown = r;
            if (bestKnown != null)
            {
                double unknown = bestKnown.Value;
                score = b => s.Worth(b) ?? unknown;
                MobFinder.Bar? top = null;
                double topScore = double.MinValue;
                foreach (var b in cands)
                {
                    if (b.TopY > 900) continue;
                    double sc = score(b);
                    if (sc > topScore + 1e-9 || (Math.Abs(sc - topScore) <= 1e-9 && top != null && b.TopY > top.Value.TopY)) { topScore = sc; top = b; }
                }
                if (top != null) fresh = top.Value;
            }
        }

        // Keep the monster we were after, unless another one is a lot closer (stops flipping between two similar ones).
        // With smart hunting: keep it while fighting it, or unless another one is clearly (25%) better.
        if (target.HasValue && now - targetTime < 0.8)
        {
            MobFinder.Bar old = target.Value;
            // where the old target should show now: the camera has turned since (a monster beside or behind shows no
            // direction, so that one is looked for where it was)
            // (by the turn the minimap arrow shows: in the game the mouse does not always turn the camera as much as asked)
            double oldX = old.CenterX;
            bool oldNear = old.TopY >= s.StopBarY - 120 && old.TopY <= 900;
            if (old.TopY <= 900)
            {
                double yawNow = targetYawSeen - AngDiff(heading, headingSeen);
                oldX = Math.Abs(yawNow) < 80 ? s.AimX + Focal * Math.Tan(yawNow * Math.PI / 180) : (yawNow > 0 ? 99999 : -99999);
            }
            MobFinder.Bar? same = null;
            double bestD = double.MaxValue;
            foreach (var b in cands)
            {
                // (a monster close by moves across the screen fast when we walk or it moves: a wider window)
                double dx = Math.Abs(b.CenterX - oldX), dy = Math.Abs(b.TopY - old.TopY);
                if (dx > (oldNear ? 420 : 260) || dy > 160) continue;
                if (dx + dy < bestD) { bestD = dx + dy; same = b; }
            }
            if (!same.HasValue && old.TopY <= 900)
            {
                // Not found. Close by, being hit: most likely it died (Imps die in one hit), so on to the nearest other
                // one in front, if any. Otherwise it was missed on this look (damage numbers, effects): keep going for it.
                // (one that was behind: a bar in front now is most likely it, turned into view)
                // (two looks in a row with another one close by, three with one further off: a dead one stays gone, a
                // missed one is mostly back on the next look)
                bool otherNear = cands.Any(b => b.TopY <= 900 && b.TopY >= s.StopBarY - 120);
                bool other = cands.Any(b => b.TopY <= 900);
                missedLooks++;
                if (old.Hp <= 0.2f || (oldNear && (otherNear ? missedLooks >= 2 : other && missedLooks >= 3)))
                {
                    if (oldNear) NoHarmProgress();        // gone for good while being hit: killed
                    return fresh;
                }
                return null;
            }
            // fighting it (close): stay on it until it is gone, whatever else shows up (bars bob as monsters move and get hit)
            if (same.HasValue && same.Value.TopY >= s.StopBarY - 120) { pickedSame = true; return same.Value; }
            if (same.HasValue)
            {
                if (score == null)
                {
                    // (a lot: 100 px. Bars bob up and down as monsters move, and two at about the same distance swapped)
                    if (fresh.TopY < same.Value.TopY + 100) { pickedSame = true; return same.Value; }
                }
                else if (same.Value.TopY >= s.StopBarY - 120 || score(same.Value) * 1.25 >= score(fresh))
                {
                    pickedSame = true;
                    return same.Value;
                }
            }
        }
        return fresh;
    }

    const double Focal = 1028;                // screen px from the eye to the 2560x1440 screen (for directions on screen)

    /// <summary>How far right of straight ahead a monster in front is (degrees, negative = left).</summary>
    double YawOf(MobFinder.Bar b) => Math.Atan((b.CenterX - s.AimX) / Focal) * 180 / Math.PI;

    /// <summary>Is this monster within 30 degrees of a direction where hunting went into lava lately?</summary>
    bool TowardLava(MobFinder.Bar b)
    {
        if (b.TopY > 900) return false;       // beside or behind: shows no direction (it turns to it first)
        double bearing = heading + Math.Atan((b.CenterX - s.AimX) / Focal) * 180 / Math.PI;
        return lavaWays.Any(w => Math.Abs(AngDiff(bearing, w.Heading)) <= 30);
    }

    void Chase(Cmd cmd)
    {
        MobFinder.Bar t = target!.Value;
        Chasing = t;
        bool behind = t.TopY > 900;
        double dx = t.CenterX - s.AimX;
        // + = the monster is to the right of straight ahead. Not simply from its spot on screen: on a step without a new
        // look the camera has already turned part of the way, and turning the full amount again overshot (left, right,
        // left...).
        double yaw = TargetYawNow;

        if (behind)
        {
            // Turn on the spot until it shows in front of us, always the same way (see behindDir). With the mouse in 30
            // degree steps, not one big jump: it must not jump past the monster to where it shows nowhere.
            if (behindDir == 0) { behindDir = dx >= 0 ? 1 : -1; behindTurned = 0; }
            cmd.TurnMs = TurnFor(behindDir * (TurnByMouse ? MouseAimDeg : 90), 1.0);
            behindTurned += Math.Abs(cmd.TurnMs * TurnRate / 1000.0);
            cmd.Status = Status = "Monster behind me: turning around";
            chaseSince = -1;
            if (behindTurned >= 360)
            {
                // all the way round and it never showed in front (standing on top of us?): leave monsters behind alone
                ignoreBehindUntil = now + 6;
                target = null;
                behindDir = 0;
            }
            return;
        }
        behindDir = 0;

        cmd.TurnMs = Math.Abs(yaw) > 2.5 ? TurnFor(yaw) : 0;
        bool close = t.TopY >= s.StopBarY;
        // Walk to it only if it was seen on the last look or two (not to a monster that may have died: that walked on
        // past the others), and when it is near only if it is nearly straight ahead (else it walked past it).
        bool seenJustNow = now - targetTime < 0.2;
        bool nearIt = t.TopY >= s.StopBarY - 120;
        cmd.Forward = !close && seenJustNow && Math.Abs(yaw) < (nearIt ? 12 : 25);
        // Hitting monsters close by without any progress (see noHarmSince): out of reach. Step closer once; if that does
        // not help either, leave it (and monsters that way) alone for a while and look round for another one.
        if (nearIt && t.TopY <= 900 && noHarmSince < 0) { noHarmSince = now; noHarmPos = Pos; stepCloserUntil = -1; }
        if (noHarmSince >= 0)
        {
            double noHarm = now - noHarmSince;
            if (noHarm > NoHarmLeaveSeconds)
            {
                ignoreBearing = Norm(heading + yaw);
                ignoreUntil = now + NoHarmIgnoreSeconds;
                ignorePos = Pos;
                target = null;
                noHarmSince = -1;
                afterFight = 360;
                cmd.Forward = false;
                cmd.Status = Status = "Cannot hurt that monster: looking for another";
                return;
            }
            if (noHarm > NoHarmStepSeconds && stepCloserUntil < 0) stepCloserUntil = now + 1.0;
            if (stepCloserUntil >= 0 && now < stepCloserUntil && Math.Abs(yaw) < 25) cmd.Forward = true;
        }
        bool near = t.TopY >= s.StopBarY - 120 && Math.Abs(yaw) < 25;
        if (near) lastNearTime = now;
        cmd.AttackGate = near || now - lastNearTime < 0.6;
        cmd.Status = Status = close ? "Fighting" : "Chasing a monster";

        // chasing without getting closer = stuck on something
        if (cmd.Forward)
        {
            if (chaseSince < 0 || t.TopY > chaseBestY + 8) { chaseSince = chaseSince < 0 ? now : chaseSince; chaseBestY = Math.Max(chaseBestY, t.TopY); chaseBestYTime = now; }
            if (chaseSince >= 0 && now - chaseBestYTime > 4.5) { chaseBestYTime = now; StartRecovery(); }
        }
        else { chaseSince = -1; chaseBestY = 0; }
    }

    void Wander(Cmd cmd)
    {
        // look all the way round; if nothing, walk a bit, look again
        if (wanderPhase == 0)
        {
            cmd.TurnMs = SweepUnits;
            cmd.Status = Status = "Looking for monsters";
            if (++wanderTicks * SweepDeg >= 380) { wanderPhase = 1; wanderTicks = 0; }
        }
        else if (lavaWays.Any(w => Math.Abs(AngDiff(heading, w.Heading)) <= 45))
        {
            // not on towards the lava it walked into a moment ago (45 degrees either side): turn some more first
            cmd.TurnMs = SweepUnits;
            cmd.Status = Status = "No monster in sight: turning away from the lava";
        }
        else
        {
            cmd.Forward = true;
            cmd.Status = Status = "No monster in sight: walking on";
            if (++wanderTicks * TickMs >= 3500) { wanderPhase = 0; wanderTicks = 0; }
        }
    }

    // ------------------------------------------------------------------ stuck
    void DetectStuck(Cmd cmd)
    {
        bool walkingStraight = cmd.Forward && recovery.Count == 0 && curPhase == null && dwellUntil < 0 && Pos.HasValue && !Lost && !TargetSeen;
        if (!walkingStraight) { fwdSince = -1; trail.Clear(); return; }
        if (fwdSince < 0) { fwdSince = now; trail.Clear(); }
        trail.Add((now, Pos!.Value));
        while (trail.Count > 0 && now - trail[0].t > 3.2) trail.RemoveAt(0);
        if (now - fwdSince >= 3.2 && trail.Count > 10)
        {
            PointF a = trail[0].p, b = trail[^1].p;
            if (Dist(b.X - a.X, b.Y - a.Y) < 3.0)
            {
                trail.Clear();
                fwdSince = -1;
                StartRecovery();
            }
        }
    }

    void StartRecovery()
    {
        StuckCount++;
        if (detourSide != 0 && Pos.HasValue)
            foreach (LavaSpot spot in lava)
                if (Dist(spot.P.X - Pos.Value.X, spot.P.Y - Pos.Value.Y) < 25) spot.Side = -detourSide;
        recoveryRound = now - lastRecovery < 15 ? recoveryRound + 1 : 0;
        lastRecovery = now;
        recovery.Clear();
        curPhase = null;
        int side = recoveryRound % 2 == 0 ? 1 : -1;
        int turnTicks(double deg) => (int)Math.Ceiling(deg / SweepDeg);
        int dirKey = Math.Sign(TurnRate) == 0 ? 1 : Math.Sign(TurnRate);

        if (recoveryRound == 0)
        {
            recovery.Enqueue(new Phase(2, true, false, true, 0, "jumping"));
            recovery.Enqueue(new Phase(6, true, false, false, 0, "jumping over it"));
            recovery.Enqueue(new Phase(2, true, false, true, 0, "jumping"));
            recovery.Enqueue(new Phase(6, true, false, false, 0, "jumping over it"));
        }
        else
        {
            double turn = recoveryRound >= 2 ? 120 : 90;
            recovery.Enqueue(new Phase(9, false, true, false, 0, "backing up"));
            recovery.Enqueue(new Phase(turnTicks(turn), false, false, false, side * dirKey * SweepUnits, "turning away"));
            recovery.Enqueue(new Phase(Math.Min(60, 22 + recoveryRound * 6), true, false, false, 0, "walking around"));
        }
    }

    void DoPhase(Cmd cmd, Phase p)
    {
        cmd.Forward = p.Fwd;
        cmd.Back = p.Back;
        cmd.Jump = p.Jump;
        cmd.TurnMs = p.TurnMsPerTick;
    }
}
