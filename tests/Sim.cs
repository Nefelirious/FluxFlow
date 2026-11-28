using FluxFlow;

namespace FluxFlow.Tests;

/// <summary>A tiny pretend world to test the walking controller: a player on a flat map with map pins, optional walls and monsters.</summary>
sealed class WalkSim
{
    public const double PxPerStud = 1 / 2.1;
    public double X, Y, Heading;                 // true player place (minimap px) and heading (deg)
    public double Speed = 7.5;                   // px per second
    public double RightKeyRate = 95;             // deg/s the heading changes while the RIGHT key is held (negative = reversed)
    public double HeadingNoise = 2, HeadingBias = 0, PinNoise = 0.5;
    public double ArrowDropChance = 0.01;
    public bool CameraWorks = true;
    public double MouseDegPerCount = 0.35;       // degrees the camera turns per mouse step (Shift-Lock; depends on sensitivity)
    public bool MouseWorks = true;               // false: the camera does not follow the mouse
    // As in the game (F9 walk logs): a big mouse move in one go only partly arrives. Up to this many steps a tick count in
    // full, of the rest only MouseBurstKeep (0 = no limit).
    public int MouseBurstSteps;
    public double MouseBurstKeep = 0.3;
    public bool PinsVisible = true;
    public bool Respawn = true;
    public List<PointF> Pins = new();            // map pins in the map frame
    public List<RectangleF> Walls = new();       // solid blocks
    public List<RectangleF> LowBlocks = new();   // can be jumped over
    public List<RectangleF> Lava = new();        // hurts while standing in it (the game shows a warning)
    public double LavaSeconds; public int LavaEntries;
    public double WarningStays;                  // the warning stays on screen this long (s) after leaving the lava
    // The dash key (the game's shadow mode): faster for a few seconds, then a cooldown. Lava does not burn in the shadow.
    public double DashSpeedUp = 1.7, DashSeconds = 3, DashCooldown = 3;
    public int Dashes, DashesWasted;             // dashes that worked, and presses while it was not ready
    public double BurnSeconds;                   // seconds in lava outside the shadow (what costs health)
    public bool LastDash;                        // the walker pressed the dash key on the last tick
    public bool LastGate;                        // the walker let Auto-attack click on the last tick
    public bool LastForward;                     // the walker held W on the last tick
    double shadowUntil = -1, dashReadyAt;
    public bool InShadow => Now < shadowUntil;
    public double BarMissChance;                 // a bar is not found on a look (damage numbers, effects, text over it)
    public double BarBob;                        // bars bob up and down by up to this many px (moving, getting hit)
    public HashSet<int> Unreachable = new();
    // Sprint: on at the start, the sprint key toggles it, dying turns it off. Without it you walk at WalkFactor.
    public bool Sprinting = true, SprintWorks = true;
    public double WalkFactor = 0.6, SlowGround = 1.0;   // SlowGround: something slowing you that sprint does not fix
    public int SprintPresses;     // monsters (by index) that cannot be hit: on a ledge, across lava...
    public int BarsEvery = 2;
    public IReadOnlyList<MobFinder.Bar>? LastSeenBars;   // the bars the walker was given on its last look (null: no look)                    // look for monster bars every Nth step (as the real walker does)
    int observeCount;
    bool wasInLava, wasBurning;
    double warningUntil = -1;
    public bool InLava => Lava.Any(r => r.Contains((float)X, (float)Y));
    public List<(double x, double y, double hp, double respawnAt)> Mobs = new();
    public List<(int Label, bool Warm, long Xp, double Tough)> MobKinds = new();   // per monster (same index); missing = plain
    public long Xp;
    public Action<WalkBrain, double>? OnTick;    // called after every step (brain, seconds of the step)
    public double MobSpeed;                      // px/s: monsters walk up to the player (areas where they come to you); 0 = they stand still
    public double KnockbackPx;                   // a monster next to the player pushes it this far...
    public double KnockbackEvery = 2.5;          // ...this often (seconds)
    public PointF? SpawnAround;                  // monsters come back around this place instead of around the player
    readonly Dictionary<int, double> nextPush = new();
    public int Kills; public double ForwardSeconds; public double GateOpenSeconds; public int GateClicksOutOfRange;
    public double Now;
    public Random Rng = new(int.Parse(Environment.GetEnvironmentVariable("SEED") ?? "7"));
    double jumpUntil;

    double Gauss() { double u = 1 - Rng.NextDouble(), v = Rng.NextDouble(); return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v); }
    static double Norm(double d) { d %= 360; return d < 0 ? d + 360 : d; }

    public WalkBrain.Obs Observe()
    {
        var o = new WalkBrain.Obs { Now = Now };
        o.HaveHeading = Rng.NextDouble() > ArrowDropChance;
        o.Heading = Norm(Heading + HeadingBias + Gauss() * HeadingNoise);
        var offs = new List<PointF>();
        if (PinsVisible)
            foreach (var p in Pins)
            {
                double dx = p.X - X, dy = p.Y - Y;
                if (Math.Abs(dx) < 128 && Math.Abs(dy) < 128) offs.Add(new PointF((float)(dx + Gauss() * PinNoise), (float)(dy + Gauss() * PinNoise)));
            }
        o.PinOffsets = offs;
        o.Bars = observeCount++ % BarsEvery == 0 ? VisibleBars() : null;
        LastSeenBars = o.Bars;
        o.InLava = (InLava && !InShadow) || Now < warningUntil;
        return o;
    }

    /// <summary>The bars the camera shows right now (no noise, so tests can look without changing the run).</summary>
    public List<MobFinder.Bar> VisibleBars()
    {
        var bars = new List<MobFinder.Bar>();
        for (int mi = 0; mi < Mobs.Count; mi++)
        {
            var m = Mobs[mi];
            var kind = Kind(mi);
            if (m.hp <= 0) continue;
            double dx = m.x - X, dy = m.y - Y;
            double hr = Heading * Math.PI / 180, fx = Math.Sin(hr), fy = -Math.Cos(hr);
            double fd = (dx * fx + dy * fy) / PxPerStud;               // studs ahead
            double ld = (dx * -fy + dy * fx) / PxPerStud;              // studs to the right
            double dist = Math.Sqrt(fd * fd + ld * ld);
            if (dist > 130) continue;                                  // too far for a name bar to show
            if (BarMissChance > 0 && Rng.NextDouble() < BarMissChance) continue;
            float bob = BarBob > 0 ? (float)((Rng.NextDouble() * 2 - 1) * BarBob) : 0f;
            if (fd > 1.5)
            {
                double yaw = Math.Atan2(ld, fd);
                if (Math.Abs(yaw) < 40 * Math.PI / 180)
                    bars.Add(new MobFinder.Bar((float)(1230 + 1028 * Math.Tan(yaw)), (float)Math.Max(200, 720 - 22 * fd) + bob, (float)Math.Clamp(m.hp, 0, 1), kind.Label, kind.Warm));
            }
            else if (dist < 14) bars.Add(new MobFinder.Bar((float)(1230 + ld * 30), 1100f, (float)Math.Clamp(m.hp, 0, 1), kind.Label, kind.Warm));   // beside/behind: low on the screen
        }
        return bars;
    }

    double MouseArrives(int steps)
    {
        int a = Math.Abs(steps);
        if (MouseBurstSteps <= 0 || a <= MouseBurstSteps) return steps;
        return Math.Sign(steps) * (MouseBurstSteps + (a - MouseBurstSteps) * MouseBurstKeep);
    }

    (int Label, bool Warm, long Xp, double Tough) Kind(int i) => i < MobKinds.Count ? MobKinds[i] : (0, false, 0, 1.0);

    bool Blocked(double x, double y, bool jumping)
    {
        foreach (var w in Walls) if (w.Contains((float)x, (float)y)) return true;
        if (!jumping) foreach (var w in LowBlocks) if (w.Contains((float)x, (float)y)) return true;
        return false;
    }

    public int LastTurnMs;                       // the turn the walker asked for on the last tick
    public void Apply(WalkBrain.Cmd c, double dt)
    {
        LastTurnMs = c.TurnMs;
        LastDash = c.Dash;
        LastGate = c.AttackGate;
        LastForward = c.Forward;
        if (c.Sprint) { SprintPresses++; if (SprintWorks) Sprinting = !Sprinting; }
        if (c.Dash)
        {
            if (Now >= dashReadyAt) { shadowUntil = Now + DashSeconds; dashReadyAt = shadowUntil + DashCooldown; Dashes++; }
            else DashesWasted++;
        }
        if (CameraWorks) Heading = Norm(Heading + (c.Mouse ? (MouseWorks ? MouseDegPerCount * MouseArrives(c.TurnMs) : 0) : RightKeyRate * c.TurnMs / 1000.0));
        if (c.Jump) jumpUntil = Now + 0.6;
        bool jumping = Now < jumpUntil;
        double v = (c.Forward ? 1 : 0) - (c.Back ? 0.6 : 0);
        if (v != 0)
        {
            double hr = Heading * Math.PI / 180;
            double sp = Speed * (InShadow ? DashSpeedUp : 1) * (Sprinting ? 1 : WalkFactor) * SlowGround;
            double nx = X + Math.Sin(hr) * sp * v * dt, ny = Y - Math.Cos(hr) * sp * v * dt;
            if (!Blocked(nx, ny, jumping)) { X = nx; Y = ny; if (c.Forward) ForwardSeconds += dt; }
        }
        // attacking: only hits a monster within 6 studs in front
        if (c.AttackGate)
        {
            GateOpenSeconds += dt;
            bool hit = false;
            for (int i = 0; i < Mobs.Count; i++)
            {
                var m = Mobs[i];
                if (m.hp <= 0 || Unreachable.Contains(i)) continue;
                double dx = m.x - X, dy = m.y - Y, hr = Heading * Math.PI / 180;
                double fd = (dx * Math.Sin(hr) + dy * -Math.Cos(hr)) / PxPerStud, ld = (dx * Math.Cos(hr) + dy * Math.Sin(hr)) / PxPerStud;
                if (fd > 0 && fd < 6.5 && Math.Abs(ld) < 4)
                {
                    hit = true;
                    m.hp -= dt / Kind(i).Tough;                    // 1 second to kill (unless tougher)
                    if (m.hp <= 0) { Kills++; Xp += Kind(i).Xp; m.respawnAt = Respawn ? Now + 4 : double.MaxValue; }
                    Mobs[i] = m;
                }
            }
            if (!hit) GateClicksOutOfRange++;
        }
        bool lava = InLava, burning = lava && !InShadow;
        if (lava) LavaSeconds += dt;
        if (burning) BurnSeconds += dt;
        if (lava && !wasInLava) LavaEntries++;
        if (!burning && wasBurning) warningUntil = Now + dt + WarningStays;
        wasInLava = lava;
        wasBurning = burning;
        Now += dt;
        for (int i = 0; i < Mobs.Count; i++)
            if (Mobs[i].hp <= 0 && Now >= Mobs[i].respawnAt)
            {
                var m = Mobs[i];
                double a = Rng.NextDouble() * 2 * Math.PI, r = 25 + Rng.NextDouble() * 35;
                double cx = SpawnAround?.X ?? X, cy = SpawnAround?.Y ?? Y;
                Mobs[i] = (cx + Math.Cos(a) * r, cy + Math.Sin(a) * r, 1.0, 0);
            }

        // monsters that come to you: walk up to the player, and knock it back now and then
        for (int i = 0; i < Mobs.Count; i++)
        {
            var m = Mobs[i];
            if (m.hp <= 0) continue;
            double dx = X - m.x, dy = Y - m.y, d = Math.Sqrt(dx * dx + dy * dy);
            if (MobSpeed > 0 && d < 60 && d > 1.5)
            {
                double step = Math.Min(MobSpeed * dt, d - 1.5);
                m.x += dx / d * step;
                m.y += dy / d * step;
                Mobs[i] = m;
            }
            if (KnockbackPx > 0 && d < 2.5 && d > 1e-6 && Now >= nextPush.GetValueOrDefault(i))
            {
                nextPush[i] = Now + KnockbackEvery;
                for (int k = 0; k < 10; k++)                // pushed away from the monster, stopped by walls
                {
                    double nx = X + dx / d * KnockbackPx / 10, ny = Y + dy / d * KnockbackPx / 10;
                    if (Blocked(nx, ny, false)) break;
                    X = nx; Y = ny;
                }
            }
        }
    }

    /// <summary>Runs the brain for the given seconds. Returns the final status.</summary>
    public string Run(WalkBrain brain, double seconds, Func<bool>? stopWhen = null)
    {
        string status = "";
        double end = Now + seconds;
        while (Now < end)
        {
            var cmd = brain.Step(Observe());
            status = cmd.Status;
            Apply(cmd, WalkBrain.TickMs / 1000.0);
            OnTick?.Invoke(brain, WalkBrain.TickMs / 1000.0);
            if (stopWhen != null && stopWhen()) break;
        }
        return status;
    }

    public double DistTo(double x, double y) => Math.Sqrt((X - x) * (X - x) + (Y - y) * (Y - y));
}
