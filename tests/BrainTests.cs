using FluxFlow;

namespace FluxFlow.Tests;

static class BrainTests
{
    static PointF P(double x, double y) => new((float)x, (float)y);

    /// <summary>Watches a hunting run: was the lava alarm raised, and should it have been (3 lava hits within 4 minutes)?</summary>
    sealed class HuntAlarm
    {
        public readonly List<double> Hits = new();
        public bool Raised;
        public int Most => Hits.Count == 0 ? 0 : Hits.Max(t => Hits.Count(u => u >= t && u - t <= 240));
        public bool Due => Most >= 3;
    }

    static HuntAlarm WatchHuntAlarm(WalkSim sim)
    {
        var a = new HuntAlarm();
        sim.OnTick = (b, dt) =>
        {
            while (a.Hits.Count < b.LavaHits) a.Hits.Add(sim.Now);
            a.Raised |= b.LavaTrouble.Contains("hunting");
        };
        return a;
    }

    // A route A -> B -> C -> back, pins spread along it so the minimap always shows some of them.
    static (RouteMap map, WalkSim sim) Course(Random? seed = null)
    {
        var sim = new WalkSim { X = 0, Y = 0, Heading = 40 };
        var pts = new[] { P(0, 0), P(90, -20), P(150, 60), P(60, 120), P(-40, 70), P(70, 20), P(10, -60), P(120, -70), P(190, 10), P(100, 150), P(-20, 150) };
        sim.Pins.AddRange(pts);
        var map = new RouteMap();
        map.Pins.AddRange(pts);
        return (map, sim);
    }

    public static void Run()
    {
        // 1 --------------------------------------------------------------- learns how fast the camera turns
        foreach (double rate in new[] { 95.0, 140.0, -110.0 })
        {
            var (map, sim) = Course();
            sim.RightKeyRate = rate;
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map });
            map.Route.AddRange(new[] { 1, 2 });
            sim.Run(brain, 6);
            T.Check(brain.Calibrated && Math.Abs(brain.TurnRate - rate) <= Math.Abs(rate) * 0.2, $"turn speed {rate} deg/s is learned within 20%", $"calibrated={brain.Calibrated} rate={brain.TurnRate:0.0}");
        }
        {
            var (map, sim) = Course();
            sim.CameraWorks = false;
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map });
            map.Route.AddRange(new[] { 1, 2 });
            string st = sim.Run(brain, 8);
            T.Check(brain.CalibrationFailed && !brain.Calibrated, "if the camera never turns, it says so instead of walking blind", st);
        }

        // 2 --------------------------------------------------------------- follows a loop route
        {
            var (map, sim) = Course();
            map.Route.AddRange(new[] { 1, 2, 3, 4 });   // B, C, D, E then repeat
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 1, AttackAtStops = false });
            var visited = new HashSet<int>();
            sim.Run(brain, 400, () => { brain.Pos.ToString(); return brain.Laps >= 1; });
            T.Check(brain.Laps >= 1, "walks a 4-stop loop and finishes a lap within 400 s", $"laps={brain.Laps} at ({sim.X:0},{sim.Y:0}) waypoint {brain.WaypointIndex}, t={sim.Now:0}");
            T.Check(sim.DistTo(map.Pins[4].X, map.Pins[4].Y) < 30 || brain.Laps >= 1, "ends close to the last stop");
        }

        // 3 --------------------------------------------------------------- noisy and biased readings
        {
            var (map, sim) = Course();
            sim.HeadingBias = 9; sim.HeadingNoise = 3.5; sim.PinNoise = 0.9; sim.ArrowDropChance = 0.05; sim.RightKeyRate = 80;
            map.Route.AddRange(new[] { 1, 2, 3 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            sim.Run(brain, 400, () => brain.Laps >= 1);
            T.Check(brain.Laps >= 1, "still finishes a lap with 9 deg bias, 3.5 deg noise, dropped readings", $"laps={brain.Laps} t={sim.Now:0}");
        }

        // 4 --------------------------------------------------------------- stuck handling
        {
            var (map, sim) = Course();
            sim.Heading = 90; sim.X = 0; sim.Y = 0;
            sim.LowBlocks.Add(new RectangleF(40, -30, 4, 60));      // a low fence across the way to B (can be jumped)
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            sim.Run(brain, 120, () => brain.WaypointIndex >= 1 || brain.Laps >= 1);
            T.Check(sim.X > 60, "gets over a low fence by jumping", $"stopped at ({sim.X:0},{sim.Y:0})");
        }
        {
            var (map, sim) = Course();
            sim.Heading = 90; sim.X = 0; sim.Y = 0;
            sim.Walls.Add(new RectangleF(40, -22, 5, 14));          // a short wall right in line with B (can be walked around)
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            sim.Run(brain, 200, () => sim.X > 70);
            T.Check(sim.X > 70, "gets around a short wall", $"stopped at ({sim.X:0},{sim.Y:0}) t={sim.Now:0}");
        }

        // 5 --------------------------------------------------------------- waits at stops and lets the clicker run
        {
            // (a monster that does not die stands at each stop: the clicker only runs at a stop with a monster near)
            var (map, sim) = Course();
            sim.Respawn = false;
            foreach (int stop in new[] { 1, 2 })
                sim.Mobs.Add((map.Pins[stop].X, map.Pins[stop].Y + 2 * WalkSim.PxPerStud, 1e9, 0));
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 6, AttackAtStops = true });
            double firstArrive = -1, gateAtStop = 0, movedWhileGate = 0;
            double lx = 0, ly = 0;
            while (sim.Now < 120)
            {
                var cmd = brain.Step(sim.Observe());
                if (cmd.AttackGate && !cmd.Forward) gateAtStop += 0.08;
                if (cmd.AttackGate && cmd.Forward) movedWhileGate += 0.08;
                sim.Apply(cmd, 0.08);
                if (firstArrive < 0 && brain.WaypointIndex >= 1) firstArrive = sim.Now;
            }
            T.Check(gateAtStop >= 5.0, "stands still with the attack on for about the dwell time at a stop", $"gate+still {gateAtStop:0.0}s");
            T.Check(movedWhileGate < 1.0, "does not click while walking between stops", $"{movedWhileGate:0.0}s");
        }

        // 6 --------------------------------------------------------------- loses the route markers
        {
            var (map, sim) = Course();
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map });
            sim.Run(brain, 15);
            sim.PinsVisible = false;
            sim.Run(brain, 40);
            T.Check(brain.Lost, "reports 'lost' when no marker is seen for a long time");
            var c = brain.Step(sim.Observe());
            T.Check(!c.Forward, "and stops walking then", c.Status);
        }

        // 7 --------------------------------------------------------------- hunting monsters
        {
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0 };
            var rng = new Random(3);
            for (int i = 0; i < 6; i++)
            {
                double a = rng.NextDouble() * 2 * Math.PI, r = 20 + rng.NextDouble() * 40;
                sim.Mobs.Add((Math.Cos(a) * r, Math.Sin(a) * r, 1.0, 0));
            }
            var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true });
            sim.Run(brain, 180);
            T.Check(sim.Kills >= 8, "hunting with no route kills at least 8 monsters in 3 minutes", $"kills {sim.Kills}");
            T.Check(sim.GateClicksOutOfRange <= sim.GateOpenSeconds / 0.08 * 0.6, "most of the clicks have a monster in reach", $"{sim.GateClicksOutOfRange} of {sim.GateOpenSeconds / 0.08:0}");
        }
        {
            // monsters directly behind the player: it turns around instead of walking away
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0 };
            sim.Mobs.Add((0, 9, 1.0, 0));   // 9 px south = behind
            var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true });
            sim.Run(brain, 40, () => sim.Kills > 0);
            T.Check(sim.Kills >= 1, "kills a monster that stands behind it", $"kills {sim.Kills} at ({sim.X:0},{sim.Y:0}) heading {sim.Heading:0}");
        }

        // 8 --------------------------------------------------------------- back-and-forth mode
        {
            var (map, sim) = Course();
            map.Route.AddRange(new[] { 1, 2, 3 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, PingPong = true, DwellSeconds = 0.3, AttackAtStops = false });
            var order = new List<int>();
            string last = "";
            while (sim.Now < 600 && order.Count < 6)
            {
                var cmd = brain.Step(sim.Observe());
                sim.Apply(cmd, 0.08);
                if (cmd.Status.StartsWith("Reached stop") && cmd.Status != last) order.Add(brain.WaypointIndex);
                last = cmd.Status;
            }
            T.Check(order.Count >= 5 && order.Take(5).SequenceEqual(new[] { 0, 1, 2, 1, 0 }), "back-and-forth mode goes 1,2,3,2,1", string.Join(",", order.Select(i => i + 1)));
        }

        // 9 --------------------------------------------------------------- hunt while on a route, then carry on
        {
            var (map, sim) = Course();
            sim.Respawn = false;
            sim.Mobs.Add((50, 10, 1.0, 0));
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = true, DwellSeconds = 0.5, AttackAtStops = false });
            sim.Run(brain, 400, () => sim.Kills >= 1 && brain.Laps >= 1);
            T.Check(sim.Kills >= 1, "kills a monster it meets on the way", $"kills {sim.Kills}");
            T.Check(brain.Laps >= 1, "and then carries on with the route", $"laps {brain.Laps} t={sim.Now:0}");
        }

        // 10 -------------------------------------------------------------- the game window loses focus for a while
        {
            var (map, sim) = Course();
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 1, AttackAtStops = false });
            sim.Run(brain, 20);
            var before = brain.Pos!.Value;
            sim.PinsVisible = false;
            sim.Now += 10;                         // Roblox was in the background: nothing moved, no ticks happened
            brain.Step(sim.Observe());
            double moved = Math.Sqrt(Math.Pow(brain.Pos!.Value.X - before.X, 2) + Math.Pow(brain.Pos!.Value.Y - before.Y, 2));
            T.Check(moved < 4, "after a pause (window not in front) it does not imagine it kept walking", $"position jumped {moved:0} px");
        }

        // 11 -------------------------------------------------------------- lava on the way between two stops
        foreach (var (pool, what) in new[] { (new RectangleF(111, 11, 18, 18), "a lava pool"), (new RectangleF(95, 12, 50, 14), "a wide lava strip") })
        {
            var (map, sim) = Course();
            sim.X = 90; sim.Y = -20;
            sim.Lava.Add(pool);                    // right across the straight line from B (90,-20) to C (150,60)
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { AvoidLava = true, Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            int entriesAfterLap2 = -1;
            string alarm = "";
            sim.OnTick = (b, dt) =>
            {
                if (b.Laps >= 2 && entriesAfterLap2 < 0) entriesAfterLap2 = sim.LavaEntries;
                if (alarm == "") alarm = b.LavaTrouble;
            };
            sim.Run(brain, 900, () => brain.Laps >= 6);
            int late = entriesAfterLap2 < 0 ? -1 : sim.LavaEntries - entriesAfterLap2;
            T.Check(brain.Laps >= 6, $"{what}: still walks the route (6 laps)", $"laps={brain.Laps} t={sim.Now:0} at ({sim.X:0},{sim.Y:0}) {brain.Status}");
            T.Check(late == 0, $"{what}: after two laps it goes around and never steps in again", $"{late} more time(s), {sim.LavaEntries} in all");
            T.Check(sim.LavaEntries == 0 || sim.LavaSeconds / sim.LavaEntries < 1.2, $"{what}: gets out quickly each time",
                $"{sim.LavaSeconds:0.0} s in lava over {sim.LavaEntries} time(s)");
            T.Check(brain.LavaGiveUps == 0 && alarm == "", $"{what}: it finds the way around, so it never gives up or raises the lava alarm",
                $"gave up {brain.LavaGiveUps} time(s), alarm '{alarm}'");
        }

        // Lava that can't be walked around (a long strip, a river right across the map). It tries a few times on one leg,
        // then walks straight through to the next stop as V1.5 did, instead of stepping in and out all night.
        foreach (var (lava, what) in new[] { (new RectangleF(60, 5, 140, 20), "a 140x20 lava strip"), (new RectangleF(-400, 15, 1000, 8), "a lava river") })
        {
            var (map, sim) = Course();
            sim.X = 90; sim.Y = -20;
            sim.Lava.Add(lava);
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { AvoidLava = true, Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            int atLap2 = -1, atLap3 = -1;
            bool said = false;
            sim.OnTick = (b, dt) =>
            {
                if (b.Laps >= 2 && atLap2 < 0) atLap2 = sim.LavaEntries;
                if (b.Laps >= 3 && atLap3 < 0) atLap3 = sim.LavaEntries;
                said |= b.Status.StartsWith("Lava! No way around it found");
            };
            sim.Run(brain, 900, () => brain.Laps >= 3);
            T.Check(brain.Laps >= 3, $"{what}: no way around, but it still walks the route (3 laps in 15 min)",
                $"laps={brain.Laps} t={sim.Now:0} lava entries {sim.LavaEntries} at ({sim.X:0},{sim.Y:0}) {brain.Status}");
            T.Check(said && brain.LavaGiveUps > 0 && brain.LavaTrouble.Contains("no way around"), $"{what}: it says so and raises the lava alarm",
                $"said {said}, gave up {brain.LavaGiveUps} time(s), alarm '{brain.LavaTrouble}'");
            T.Check(atLap3 >= 0 && atLap3 - atLap2 <= 2, $"{what}: once it knows, it steps in only once per crossing, as V1.5 did",
                $"{atLap3 - atLap2} time(s) in the third lap, {sim.LavaEntries} in all");
            sim.Lava.Clear();
            sim.Run(brain, 400);
            T.Check(brain.LavaTrouble == "", $"{what}: the lava alarm goes away by itself when lava no longer gets in the way", brain.LavaTrouble);
        }

        // The game's warning may stay on screen a moment after leaving the lava (the real timing is not known yet). If it is
        // gone within a second it backs out once each time, not three times. Walking back in while the warning is still up
        // counts as a new time.
        foreach (double stays in new[] { 1.0, 6.0 })
        {
            var (map, sim) = Course();
            sim.X = 90; sim.Y = -20;
            sim.WarningStays = stays;
            sim.Lava.Add(new RectangleF(111, 11, 18, 18));
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { AvoidLava = true, Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            double backing = 0;
            while (sim.Now < 900 && brain.Laps < 6)
            {
                var cmd = brain.Step(sim.Observe());
                if (cmd.Back) backing += 0.08;
                sim.Apply(cmd, 0.08);
            }
            T.Check(brain.Laps >= 6, $"warning stays up {stays} s: still walks the route (6 laps)", $"laps={brain.Laps} t={sim.Now:0} {brain.Status}");
            if (stays <= 1)
                T.Check(sim.LavaEntries > 0 && backing / sim.LavaEntries <= 1.2, $"warning stays up {stays} s: backs out once each time",
                    $"{backing:0.0} s backing over {sim.LavaEntries} time(s)");
            T.Check(brain.LavaHits >= sim.LavaEntries && sim.LavaSeconds / Math.Max(1, sim.LavaEntries) < 1.2,
                $"warning stays up {stays} s: walking back in is noticed, and it gets out quickly",
                $"{brain.LavaHits} counted, {sim.LavaEntries} real, {sim.LavaSeconds:0.0} s in lava");
        }

        {
            // no route and no map position: it can only back out and turn away
            var sim = new WalkSim { X = 0, Y = 0, Heading = 90 };
            sim.Lava.Add(new RectangleF(10, -30, 30, 60));
            var brain = new WalkBrain(new WalkBrain.Settings { AvoidLava = true, Hunt = true });
            sim.Run(brain, 90);
            T.Check(sim.LavaEntries > 0 && sim.LavaSeconds / sim.LavaEntries < 1.2, "without a route it still backs straight out of lava",
                $"{sim.LavaSeconds:0.0} s in lava over {sim.LavaEntries} time(s)");
            T.Check(brain.LavaHits == sim.LavaEntries, "it counts each time it walked into lava", $"{brain.LavaHits} counted, {sim.LavaEntries} real");
        }

        // 12 -------------------------------------------------------------- a monster across lava
        {
            // no route; the monster stands still 40 px away, beyond a 10 px strip of lava
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
            sim.Lava.Add(new RectangleF(-400, -22, 800, 10));
            sim.Mobs.Add((0, -40, 1.0, 0));
            var brain = new WalkBrain(new WalkBrain.Settings { AvoidLava = true, Hunt = true });
            var alarm = WatchHuntAlarm(sim);
            sim.Run(brain, 300);
            T.Check(sim.LavaEntries <= 12, "a monster across lava: it stops chasing that way instead of dipping in again and again",
                $"{sim.LavaEntries} lava entries in 300 s, kills {sim.Kills}");
            T.Check(alarm.Raised == alarm.Due, "a monster across lava: lava hits while hunting count toward the alarm (3 in 4 min)",
                $"raised {alarm.Raised}, most hits in 4 min {alarm.Most}");
        }
        {
            // three monsters across the lava, a little apart: it goes after each one in turn
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
            sim.Lava.Add(new RectangleF(-400, -22, 800, 10));
            foreach (double x in new[] { -30.0, 0, 30 }) sim.Mobs.Add((x, -40, 1.0, 0));
            var brain = new WalkBrain(new WalkBrain.Settings { AvoidLava = true, Hunt = true });
            var alarm = WatchHuntAlarm(sim);
            sim.Run(brain, 300);
            T.Check(sim.LavaEntries <= 15, "three monsters across lava: it does not keep dipping in", $"{sim.LavaEntries} lava entries in 300 s, kills {sim.Kills}");
            T.Check(alarm.Raised == alarm.Due, "three monsters across lava: lava hits while hunting count toward the alarm (3 in 4 min)",
                $"raised {alarm.Raised}, most hits in 4 min {alarm.Most}");
        }

        // 13 -------------------------------------------------------------- looks around at the stops while hunting
        {
            // "Stand here" route (one marker), as where monsters come to you: a monster stands behind the player, too far
            // to show as "beside or behind". Waiting at the marker, it looks around, finds it and goes for it.
            var (map, sim) = Course();
            sim.Respawn = false;
            sim.X = 90; sim.Y = -20; sim.Heading = 0;          // on marker B, facing north
            sim.Mobs.Add((90, 5, 1.0, 0));                     // 25 px south of the marker: behind
            map.Route.Add(1);
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = true, DwellSeconds = 3, AttackAtStops = false });
            sim.Run(brain, 120, () => sim.Kills >= 1);
            T.Check(sim.Kills >= 1, "hunting at a stop: it looks around and finds a monster behind it", $"kills {sim.Kills} t={sim.Now:0}");

            // without Hunt it just waits (no turning on the spot)
            var (map2, sim2) = Course();
            map2.Route.AddRange(new[] { 1, 2 });
            var walk = new WalkBrain(new WalkBrain.Settings { Map = map2, DwellSeconds = 3, AttackAtStops = false });
            int turningWhileWaiting = 0;
            sim2.OnTick = (b, dt) => { if (b.Status.StartsWith("Waiting") && sim2.LastTurnMs != 0) turningWhileWaiting++; };
            sim2.Run(walk, 120, () => walk.Laps >= 2);
            T.Check(turningWhileWaiting == 0, "without Hunt it does not turn while waiting at a stop", $"{turningWhileWaiting} tick(s) turning");
        }

        // 15 -------------------------------------------------------------- several monsters near: pick one and stay on it
        {
            // Two or three monsters at about the same distance, left and right. It must not flip between them, turning
            // left and right without ever reaching one.
            foreach (var (what, mobs) in new[] {
                ("two, left and right", new[] { (-35.0, 22.0), (35.0, 22.0) }),
                ("two, left and right, a bit nearer", new[] { (-30.0, 16.0), (30.0, 17.0) }),
                ("three around in front", new[] { (-38.0, 25.0), (0.0, 30.0), (36.0, 24.0) }),
                ("one ahead-left, one far right", new[] { (-20.0, 20.0), (50.0, 18.0) }) })
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
                foreach (var (bearing, studs) in mobs)
                {
                    double a = bearing * Math.PI / 180, r = studs * WalkSim.PxPerStud;
                    sim.Mobs.Add((Math.Sin(a) * r, -Math.Cos(a) * r, 1.0, 0));
                }
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true });
                int reversals = 0, lastSign = 0;
                sim.OnTick = (b, dt) =>
                {
                    if (b.Chasing == null || sim.LastTurnMs == 0) return;
                    int sg = Math.Sign(sim.LastTurnMs);
                    if (lastSign != 0 && sg != lastSign) reversals++;
                    lastSign = sg;
                };
                sim.Run(brain, 6, () => brain.Calibrated);
                double start = sim.Now;
                reversals = 0; lastSign = 0;
                sim.Run(brain, 20, () => sim.Kills >= 1);
                T.Check(sim.Kills >= 1 && sim.Now - start < 8 && reversals <= 1, $"several monsters near ({what}): goes for one without turning back and forth",
                    $"first kill after {sim.Now - start:0.0} s, {reversals} turn reversals, kills {sim.Kills}");
            }
        }

        // 24 -------------------------------------------------------------- sprint back on after dying
        {
            // 28.11: killed at 5 am; you come back on the same spot, but sprint was off (and the weapon put away), and it
            // walked on slowly for hours. Sprint is a toggle (Shift), so it must press it only when it is clearly off.
            (WalkSim sim, int pressesBefore) Walk(bool keep, Action<WalkSim> at40)
            {
                var (map, sim) = Course();
                map.Route.AddRange(new[] { 1, 2, 3 });
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false, KeepSprint = keep });
                sim.Run(brain, 40);
                int before = sim.SprintPresses;
                at40(sim);
                sim.Run(brain, 100);
                return (sim, before);
            }
            var died = Walk(true, s => s.Sprinting = false);
            T.Check(died.pressesBefore == 0 && died.sim.Sprinting && died.sim.SprintPresses == 1,
                "after dying (sprint off): it presses sprint once and it is back on",
                $"{died.pressesBefore} presses before, {died.sim.SprintPresses - died.pressesBefore} after, sprinting {died.sim.Sprinting}");
            var ground = Walk(true, s => s.SlowGround = 0.5);
            T.Check(ground.sim.Sprinting && ground.sim.SprintPresses - ground.pressesBefore <= 2,
                "slow for another reason (sprint does not help): it undoes its press and leaves it",
                $"{ground.sim.SprintPresses - ground.pressesBefore} presses, sprinting {ground.sim.Sprinting}");
            var off = Walk(false, s => s.Sprinting = false);
            T.Check(off.sim.SprintPresses == 0, "Keep sprint on switched off: it never presses sprint", $"{off.sim.SprintPresses} presses");
        }

        // 23 -------------------------------------------------------------- a monster it cannot hurt (out of reach)
        {
            // F9 walk log of 28.11 12:08: 30 s standing and hitting a monster whose bar looked close but whose health never
            // went down (about 70% the whole time). It must step closer, and then leave it for one it can hurt.
            foreach (bool mouse in new[] { false, true })
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
                sim.Mobs.Add((0, -4 * WalkSim.PxPerStud, 0.7, 0));                          // straight ahead, bar looks close
                sim.Unreachable.Add(0);
                double a = 120 * Math.PI / 180, r = 14 * WalkSim.PxPerStud;
                sim.Mobs.Add((Math.Sin(a) * r, -Math.Cos(a) * r, 1.0, 0));                 // another one, behind to the right
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = mouse });
                sim.Run(brain, 8, () => brain.Calibrated);
                double t0 = sim.Now, onIt = 0;
                sim.OnTick = (b, dt) => { if (b.Status == "Fighting" && sim.Mobs[1].hp > 0) onIt += dt; };
                sim.Run(brain, 60, () => sim.Kills >= 1);
                T.Check(sim.Kills >= 1 && sim.Now - t0 < 30, $"a monster it cannot hurt ({(mouse ? "mouse" : "arrow keys")}): leaves it and kills another",
                    $"killed the other after {sim.Now - t0:0} s, {onIt:0} s hitting the one out of reach");
            }
        }

        // 21 -------------------------------------------------------------- the game's mouse: big moves only partly arrive
        {
            // From the F9 walk logs: small moves turned about 0.27 degrees a step, big ones (200-700 steps at once) about
            // 0.1. Learning from big moves and then correcting with small ones overshot every step (309, 323, 309, 323...
            // degrees while walking to a stop). Heading readings wobble a few degrees, so some left-right corrections are
            // normal: with the mouse it must not wobble more than with the arrow keys (it was 325-346 against about 100).
            (int laps, int wobbles, double rate, double swing) Walk(bool mouse)
            {
                var (map, sim) = Course();
                sim.MouseDegPerCount = 0.27; sim.MouseBurstSteps = 40; sim.MouseBurstKeep = 0.3; sim.HeadingNoise = 3;   // fits the logs: 53 steps 14 deg, 200 20, 394 33, 706 71
                map.Route.AddRange(new[] { 1, 2, 3 });
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false, TurnWithMouse = mouse });
                int wobbles = 0, lastSign = 0, steps = 0;
                double lastHead = sim.Heading, swingSum = 0;
                sim.OnTick = (b, dt) =>
                {
                    double turned = Math.Abs(((sim.Heading - lastHead + 540) % 360) - 180);
                    lastHead = sim.Heading;
                    if (!b.Status.StartsWith("Walking to stop")) { lastSign = 0; return; }
                    swingSum += turned; steps++;
                    if (sim.LastTurnMs == 0) return;
                    int sg = Math.Sign(sim.LastTurnMs);
                    if (lastSign != 0 && sg != lastSign) wobbles++;
                    lastSign = sg;
                };
                sim.Run(brain, 240, () => brain.Laps >= 2);
                return (brain.Laps, wobbles, brain.TurnRate / 1000, swingSum / Math.Max(1, steps));
            }
            var keysWalk = Walk(false);
            var mouseWalk = Walk(true);
            T.Check(mouseWalk.laps >= 2 && mouseWalk.wobbles <= keysWalk.wobbles * 1.5 + 10 && mouseWalk.swing <= keysWalk.swing * 1.5 + 0.5,
                "the game's mouse (big moves only partly arrive): walks to the stops wobbling no more than with the arrow keys",
                $"{mouseWalk.wobbles} left-right changes, {mouseWalk.swing:0.0} deg turned a step with the mouse ({mouseWalk.rate:0.###} deg/step learned, 0.27 real); " +
                $"{keysWalk.wobbles} and {keysWalk.swing:0.0} deg with the arrow keys");
        }

        // 22 -------------------------------------------------------------- one-hit kills in a crowd (Imps die in one hit)
        {
            // From the F9 walk logs: a monster's bar is gone on the next look because it died. It must go for the next
            // monster near it, not walk on towards the dead one (past other monsters) or turn far away to the next stop.
            int sprintPresses = 0;
            int Kills(bool mouse, out int pastClose)
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, BarMissChance = 0.2, BarBob = 30, MobSpeed = 2 };
                if (mouse) { sim.MouseDegPerCount = 0.27; sim.MouseBurstSteps = 40; sim.MouseBurstKeep = 0.3; }
                var rng = new Random(5);
                for (int i = 0; i < 7; i++)
                {
                    double a = rng.NextDouble() * 2 * Math.PI, r = (8 + rng.NextDouble() * 16) * WalkSim.PxPerStud;
                    sim.Mobs.Add((Math.Sin(a) * r, -Math.Cos(a) * r, 1.0, 0));
                    sim.MobKinds.Add((57, false, 10, 0.1));             // dies in about one hit
                }
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = mouse, KeepSprint = true });
                sim.Run(brain, 8, () => brain.Calibrated);
                int k0 = sim.Kills, past = 0;
                sim.OnTick = (b, dt) =>
                {
                    // walking on while a live monster is close beside (within 5 studs, more than 35 degrees off): passing it
                    if (!sim.LastForward) return;
                    double hr = sim.Heading * Math.PI / 180;
                    foreach (var m in sim.Mobs)
                    {
                        if (m.hp <= 0) continue;
                        double dx = m.x - sim.X, dy = m.y - sim.Y, d = Math.Sqrt(dx * dx + dy * dy) / WalkSim.PxPerStud;
                        double fd = (dx * Math.Sin(hr) - dy * Math.Cos(hr)) / WalkSim.PxPerStud;
                        if (d < 5 && d > 0.5 && fd < d * Math.Cos(35 * Math.PI / 180)) { past++; break; }
                    }
                };
                sim.Run(brain, 120);
                pastClose = past;
                sprintPresses = sim.SprintPresses;
                return sim.Kills - k0;
            }
            foreach (bool mouse in new[] { false, true })
            {
                int kills = Kills(mouse, out int past);
                // (before: 25-37 kills and 15-62 steps walking past a close monster. Kills vary a lot here, 21-41: without
                // a route it may chase monsters far from where new ones show up)
                T.Check(sprintPresses == 0, $"hunting in a crowd with Keep sprint on ({(mouse ? "mouse" : "arrow keys")}): it never presses sprint (it stays on)",
                    $"{sprintPresses} presses");
                T.Check(kills >= 15 && past <= 20, $"one-hit kills in a crowd ({(mouse ? "mouse" : "arrow keys")}): on to the next monster, not walking past them",
                    $"{kills} kills in 2 minutes, {past} steps walking on past a close monster");
            }
        }

        // 20 -------------------------------------------------------------- the line for the F9 walk log
        {
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
            sim.Mobs.Add((7 * WalkSim.PxPerStud, -12 * WalkSim.PxPerStud, 1.0, 0));   // ahead, to the right: it turns to it
            var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = true });
            sim.Run(brain, 8, () => brain.Calibrated);
            string line = "";
            for (int i = 0; i < 4 && !line.Contains("bars "); i++)
            {
                var o = sim.Observe();
                var c = brain.Step(o);
                line = brain.LogLine(o, c);
                sim.Apply(c, 0.08);
            }
            T.Check(line.Contains("bars (") && line.Contains("target (") && line.Contains("turn ") && line.Contains("mouse") && line.Contains("Chasing"),
                "F9 walk log: one line per step with the bars seen, the monster picked, the turn and the status", line);
            T.Check(brain.LogHeader().Contains("mouse") && brain.LogHeader().Contains("deg"), "F9 walk log: a first line says how it turns", brain.LogHeader());
        }

        // 19 -------------------------------------------------------------- Auto-attack at stops only with a monster near
        {
            foreach (bool hunt in new[] { false, true })
            {
                // no monster anywhere: it never clicks while waiting at the stops
                var (map, sim) = Course();
                map.Route.AddRange(new[] { 1, 2 });
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = hunt, DwellSeconds = 2, AttackAtStops = true });
                int waiting = 0, clicking = 0;
                sim.OnTick = (b, dt) => { if (b.Status.StartsWith("Waiting")) { waiting++; if (sim.LastGate) clicking++; } };
                sim.Run(brain, 120, () => brain.Laps >= 2);
                T.Check(waiting > 20 && clicking == 0, $"Auto-attack, no monster near ({(hunt ? "hunting" : "not hunting")}): no clicking at the stops",
                    $"clicking on {clicking} of {waiting} waiting steps");
            }
            foreach (var (what, mx, my) in new[] { ("close in front", 90.0, -20 - 4 * WalkSim.PxPerStud), ("right beside", 90 + 3 * WalkSim.PxPerStud, -20.0) })
            {
                // a monster at the stop (not hunting, so it does not go for it): it clicks while one is near
                var (map, sim) = Course();
                sim.X = 90; sim.Y = -20; sim.Heading = 0; sim.Respawn = false;
                sim.Mobs.Add((mx, my, 1e9, 0));                    // does not die
                map.Route.Add(1);
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 30, AttackAtStops = true });
                int waiting = 0, clicking = 0;
                sim.OnTick = (b, dt) => { if (b.Status.StartsWith("Waiting")) { waiting++; if (sim.LastGate) clicking++; } };
                sim.Run(brain, 25);
                T.Check(waiting > 20 && clicking >= waiting * 0.8, $"Auto-attack at a stop, a monster {what}: it clicks",
                    $"clicking on {clicking} of {waiting} waiting steps");
            }
        }

        // 18 -------------------------------------------------------------- bars missed now and then, bobbing: stay on one monster
        {
            // In the game a monster's bar is not found on every look (damage numbers, hit effects, the player's title
            // over it) and bars bob as monsters move and get hit. It must stay on its monster through that, not take
            // another one the moment its own is missed, and not walk off after one hit.
            foreach (bool mouse in new[] { false, true })
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, BarMissChance = 0.3, BarBob = 45, MobSpeed = 2, KnockbackPx = 1.0 };
                foreach (double bearing in new[] { -50.0, -10.0, 25.0, 70.0 })
                {
                    double a = bearing * Math.PI / 180, r = 22 * WalkSim.PxPerStud;
                    sim.Mobs.Add((Math.Sin(a) * r, -Math.Cos(a) * r, 1.0, 0));
                }
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = mouse });
                sim.Run(brain, 8, () => brain.Calibrated);
                int switches = 0, reversals = 0, lastSign = 0;
                float lastHp = -1;
                MobFinder.Bar? last = null;
                sim.OnTick = (b, dt) =>
                {
                    var t = b.Chasing;
                    // a switch: it was fighting a monster that was not dying, and now it is after one in a different spot
                    if (last is MobFinder.Bar l && t is MobFinder.Bar n && l.TopY >= 560 && l.TopY <= 900 && l.Hp > 0.25 &&
                        (Math.Abs(n.CenterX - l.CenterX) > 300 || Math.Abs(n.Hp - l.Hp) > 0.5))
                        switches++;
                    last = t;
                    if (t == null || sim.LastTurnMs == 0 || t.Value.TopY > 900) return;
                    int sg = Math.Sign(sim.LastTurnMs);
                    if (lastSign != 0 && sg != lastSign) reversals++;
                    lastSign = sg;
                };
                sim.Run(brain, 90);
                // (before: 37 switches with the arrow keys, 18 with the mouse. Some remain: in a crowd from a monster to one side
                // to the one right in front that is being hit too, and after two or three missed looks in a row, taken for
                // dead: in the game Imps die in one hit, and waiting for a dead one wasted time and walked past others)
                T.Check(sim.Kills >= 10 && switches <= 16 && reversals <= sim.Kills * 2.5,
                    $"bars missed 30% of the time and bobbing ({(mouse ? "mouse" : "arrow keys")}): stays on one monster until it dies",
                    $"{sim.Kills} kills in 90 s, {switches} switches away from a monster it was fighting, {reversals} turn reversals");
            }
        }

        // 17 -------------------------------------------------------------- a monster right behind: no turning left and right
        {
            // Right behind, its bar is near the middle of the screen, and which side it is on flips with every small turn.
            // It must pick a way and keep turning that way. One so close it never shows in front (standing on the
            // player) is left alone after a full circle, instead of turning for ever.
            foreach (bool mouse in new[] { false, true })
                foreach (var (what, studsBehind, side) in new[] { ("3 studs behind", 3.0, 0.02), ("right on top of it", 0.3, -0.02) })
                {
                    var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
                    sim.Mobs.Add((side, studsBehind * WalkSim.PxPerStud, 1.0, 0));
                    var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = mouse });
                    sim.Run(brain, 8, () => brain.Calibrated);
                    int reversals = 0, lastSign = 0;
                    double behindSeconds = 0;
                    sim.OnTick = (b, dt) =>
                    {
                        if (!b.Status.StartsWith("Monster behind")) return;
                        behindSeconds += dt;
                        if (sim.LastTurnMs == 0) return;
                        int sg = Math.Sign(sim.LastTurnMs);
                        if (lastSign != 0 && sg != lastSign) reversals++;
                        lastSign = sg;
                    };
                    sim.Run(brain, 20, () => sim.Kills >= 1);
                    bool onTop = studsBehind < 1;
                    T.Check(reversals == 0 && (onTop ? behindSeconds < 8 : sim.Kills >= 1),
                        $"a monster {what} ({(mouse ? "mouse" : "arrow keys")}): turns one way only" + (onTop ? ", and gives up on it after a circle" : ", and gets it"),
                        $"{reversals} turn reversals, {behindSeconds:0.0} s turning for it, kills {sim.Kills}");
                }
        }

        // 16 -------------------------------------------------------------- turning with the mouse (much faster)
        {
            // it learns how far the camera turns per mouse step, whatever the mouse sensitivity is
            foreach (double degPerCount in new[] { 0.03, 0.35, 1.2 })
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, MouseDegPerCount = degPerCount };
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = true });
                sim.Run(brain, 6, () => brain.Calibrated || brain.CalibrationFailed);
                T.Check(brain.Calibrated && brain.TurnByMouse && Math.Abs(brain.TurnRate / 1000 / degPerCount - 1) < 0.25,
                    $"mouse turning: learns {degPerCount} degrees per mouse step",
                    $"calibrated {brain.Calibrated}, mouse {brain.TurnByMouse}, {brain.TurnRate / 1000:0.###} deg/step");
            }
            // the camera does not follow the mouse: it goes back to the arrow keys by itself
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, MouseWorks = false };
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = true });
                sim.Run(brain, 10, () => brain.Calibrated || brain.CalibrationFailed);
                T.Check(brain.Calibrated && !brain.TurnByMouse && Math.Abs(brain.TurnRate / sim.RightKeyRate - 1) < 0.25,
                    "mouse turning: the camera ignores the mouse, so it uses the arrow keys",
                    $"calibrated {brain.Calibrated}, mouse {brain.TurnByMouse}, rate {brain.TurnRate:0}");
            }

            // much faster: looking all the way round at a stop, and turning to a monster behind
            (double lookSeconds, double behindSeconds) Timing(bool mouse)
            {
                var (map, sim) = Course();
                sim.X = 90; sim.Y = -20; sim.Heading = 0;
                map.Route.Add(1);
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = true, DwellSeconds = 0.5, AttackAtStops = false, TurnWithMouse = mouse });
                int looking = 0;
                sim.OnTick = (b, dt) => { if (b.Status.Contains("looking around")) looking++; };
                sim.Run(brain, 30, () => brain.Laps >= 1);
                var sim2 = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
                sim2.Mobs.Add((0, 9 * WalkSim.PxPerStud, 1.0, 0));        // 9 studs straight behind
                var brain2 = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = mouse });
                sim2.Run(brain2, 6, () => brain2.Calibrated);
                double t0 = sim2.Now;
                sim2.Run(brain2, 20, () => sim2.Kills >= 1);
                return (looking * WalkBrain.TickMs / 1000.0, sim2.Now - t0);
            }
            var keys = Timing(false);
            var fast = Timing(true);
            T.Check(fast.lookSeconds <= 2.0 && fast.lookSeconds < keys.lookSeconds * 0.6,
                "mouse turning: looking all the way round at a stop is much quicker",
                $"{fast.lookSeconds:0.0} s with the mouse, {keys.lookSeconds:0.0} s with the arrow keys");
            T.Check(fast.behindSeconds < keys.behindSeconds - 0.5, "mouse turning: a monster behind is reached quicker",
                $"killed after {fast.behindSeconds:0.0} s with the mouse, {keys.behindSeconds:0.0} s with the arrow keys");

            // the monster behind a stop is still found when looking round fast, and several monsters near: no flipping
            {
                var (map, sim) = Course();
                sim.Respawn = false;
                sim.X = 90; sim.Y = -20; sim.Heading = 0;
                sim.Mobs.Add((90, 5, 1.0, 0));
                map.Route.Add(1);
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = true, DwellSeconds = 3, AttackAtStops = false, TurnWithMouse = true });
                sim.Run(brain, 120, () => sim.Kills >= 1);
                T.Check(sim.Kills >= 1, "mouse turning: looking around at a stop still finds a monster behind it", $"kills {sim.Kills} t={sim.Now:0}");
            }
            {
                var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Respawn = false };
                foreach (var (bearing, studs) in new[] { (-38.0, 25.0), (0.0, 30.0), (36.0, 24.0) })
                {
                    double a = bearing * Math.PI / 180, r = studs * WalkSim.PxPerStud;
                    sim.Mobs.Add((Math.Sin(a) * r, -Math.Cos(a) * r, 1.0, 0));
                }
                var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true, TurnWithMouse = true });
                int reversals = 0, lastSign = 0;
                sim.OnTick = (b, dt) =>
                {
                    if (b.Chasing == null || sim.LastTurnMs == 0) return;
                    int sg = Math.Sign(sim.LastTurnMs);
                    if (lastSign != 0 && sg != lastSign) reversals++;
                    lastSign = sg;
                };
                sim.Run(brain, 6, () => brain.Calibrated);
                reversals = 0; lastSign = 0;
                double start = sim.Now;
                sim.Run(brain, 20, () => sim.Kills >= 1);
                T.Check(sim.Kills >= 1 && sim.Now - start < 8 && reversals <= 1, "mouse turning: several monsters near, goes for one without turning back and forth",
                    $"first kill after {sim.Now - start:0.0} s, {reversals} turn reversals");
            }
        }

        // 15b ------------------------------------------------------------- monsters walk up from all sides while it fights
        {
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0, MobSpeed = 4, KnockbackPx = 1.5 };
            foreach (double bearing in new[] { -60.0, -15.0, 30.0, 75.0, 160.0 })
            {
                double a = bearing * Math.PI / 180, r = 20 * WalkSim.PxPerStud;
                sim.Mobs.Add((Math.Sin(a) * r, -Math.Cos(a) * r, 1.0, 0));
            }
            var brain = new WalkBrain(new WalkBrain.Settings { Hunt = true });
            int reversals = 0, lastSign = 0, turning = 0;
            sim.OnTick = (b, dt) =>
            {
                if (b.Chasing == null || sim.LastTurnMs == 0 || b.Chasing.Value.TopY > 900) return;
                turning++;
                int sg = Math.Sign(sim.LastTurnMs);
                if (lastSign != 0 && sg != lastSign) reversals++;
                lastSign = sg;
            };
            sim.Run(brain, 6, () => brain.Calibrated);
            reversals = 0; lastSign = 0; turning = 0;
            sim.Run(brain, 60);
            T.Check(sim.Kills >= 15 && reversals <= 20, "monsters walking up from all sides: keeps killing, little turning back and forth",
                $"{sim.Kills} kills in 60 s, {reversals} turn reversals over {turning} turning steps");
        }

        // 14 -------------------------------------------------------------- the dash key (the game's shadow mode)
        {
            // long legs: dashing gets round the route faster. It never presses again before the dash is ready.
            (WalkSim sim, WalkBrain brain) Laps(bool dash)
            {
                var (map, sim) = Course();
                sim.X = 90; sim.Y = -20;
                map.Route.AddRange(new[] { 1, 2, 3 });       // B, C, D: legs of about 100, 108 and 143 px
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false, Dash = dash });
                sim.Run(brain, 240);
                return (sim, brain);
            }
            var (plainSim, plain) = Laps(false);
            var (dashSim, dashed) = Laps(true);
            T.Check(plainSim.Dashes + plainSim.DashesWasted == 0, "dash off: it never presses the dash key", $"{plainSim.Dashes + plainSim.DashesWasted} press(es)");
            T.Check(dashed.Laps > plain.Laps && dashSim.Dashes >= 10, "dash on: more laps in the same time",
                $"laps {dashed.Laps} with dash ({dashSim.Dashes} dashes), {plain.Laps} without");
            T.Check(dashSim.DashesWasted == 0, "dash on: never pressed again before it is ready", $"{dashSim.DashesWasted} wasted press(es)");

            // hunting: never dashes while going for a monster or while waiting at a stop
            {
                var (map, sim) = Course();
                sim.X = 90; sim.Y = -20;
                foreach (var m in new[] { (120.0, 20.0), (100.0, 100.0), (20.0, 90.0) }) sim.Mobs.Add((m.Item1, m.Item2, 1.0, 0));
                map.Route.AddRange(new[] { 1, 2, 3 });
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = true, DwellSeconds = 1, AttackAtStops = false, Dash = true });
                int badDashes = 0;
                sim.OnTick = (b, dt) =>
                {
                    if (sim.LastDash && (b.Chasing != null || b.Status.StartsWith("Waiting"))) badDashes++;
                };
                sim.Run(brain, 240);
                T.Check(sim.Kills >= 3 && badDashes == 0, "dash on, hunting: never dashes while chasing or waiting at a stop",
                    $"{badDashes} bad dash(es), {sim.Kills} kills, {sim.Dashes} dashes");
            }

            // lava across the route (Back out of lava off): it dashes when the warning shows, remembers the place, and
            // on later laps dashes just before it, so the shadow covers the crossing
            (WalkSim sim, WalkBrain brain) Crossings(bool dash)
            {
                var (map, sim) = Course();
                sim.X = 90; sim.Y = -20;
                sim.Lava.Add(new RectangleF(60, 12, 140, 20));   // a strip across the leg from B (90,-20) to C (150,60)
                map.Route.AddRange(new[] { 1, 2 });
                var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false, Dash = dash });
                sim.Run(brain, 900, () => brain.Laps >= 8);
                return (sim, brain);
            }
            var (burnSim, _) = Crossings(false);
            var (shadowSim, shadowBrain) = Crossings(true);
            T.Check(shadowBrain.Laps >= 8 && shadowSim.LavaEntries >= 8, "dash on, lava on the route: it still walks the route through it",
                $"laps {shadowBrain.Laps}, {shadowSim.LavaEntries} crossing(s)");
            T.Check(shadowSim.BurnSeconds <= 0.3 * burnSim.BurnSeconds, "dash on, lava on the route: far less time burning",
                $"{shadowSim.BurnSeconds:0.0} s burning with dash, {burnSim.BurnSeconds:0.0} s without");
            T.Check(shadowSim.DashesWasted == 0 && shadowBrain.LavaHits == 0, "dash on, lava on the route: no wasted presses, no backing out",
                $"{shadowSim.DashesWasted} wasted, {shadowBrain.LavaHits} back-outs");
        }

        // 12 -------------------------------------------------------------- lava, with "Back out of lava" off (the default)
        {
            // When a route has to cross lava, backing out and trying again costs far more health than running through.
            var (map, sim) = Course();
            sim.X = 90; sim.Y = -20;
            sim.Lava.Add(new RectangleF(60, 12, 140, 20));   // a strip across the leg from B (90,-20) to C (150,60)
            map.Route.AddRange(new[] { 1, 2 });
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, DwellSeconds = 0.5, AttackAtStops = false });
            bool backedOut = false;
            sim.OnTick = (b, dt) => { if (b.Status.Contains("lava", StringComparison.OrdinalIgnoreCase)) backedOut = true; };
            sim.Run(brain, 900, () => brain.Laps >= 6);
            T.Check(brain.Laps >= 6, "lava avoidance off: it walks the route through the lava (6 laps)", $"laps={brain.Laps} t={sim.Now:0}");
            T.Check(!backedOut && brain.LavaHits == 0, "lava avoidance off: it never backs out or reacts to the warning",
                $"backed out {backedOut}, {brain.LavaHits} lava hit(s) counted");
            T.Check(sim.LavaEntries > 0 && sim.LavaSeconds / sim.LavaEntries < 4, "lava avoidance off: each crossing is one straight run",
                $"{sim.LavaSeconds:0.0} s in lava over {sim.LavaEntries} crossing(s)");
        }
    }
}
