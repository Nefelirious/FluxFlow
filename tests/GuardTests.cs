using FluxFlow;

namespace FluxFlow.Tests;

/// <summary>
/// Areas where monsters come to you and knock you back: standing still (the old Auto-attack) versus Auto-walk with
/// Hunt and a route of just one marker (it turns to the monsters and walks back to the marker after being pushed).
/// </summary>
static class GuardTests
{
    static WalkSim Arena(int seed)
    {
        var sim = new WalkSim
        {
            X = 0, Y = 0, Heading = 0, Rng = new Random(seed),
            MobSpeed = 3, KnockbackPx = 6, KnockbackEvery = 2.5, SpawnAround = new PointF(0, 0)
        };
        sim.Pins.Add(new PointF(0, 0));
        sim.Walls.Add(new RectangleF(14, -40, 10, 80));              // a wall 14 px east of the spot
        var rng = new Random(seed + 100);
        for (int i = 0; i < 5; i++)
        {
            double a = rng.NextDouble() * 2 * Math.PI, r = 15 + rng.NextDouble() * 25;
            sim.Mobs.Add((Math.Cos(a) * r, Math.Sin(a) * r, 1.0, 0));
        }
        return sim;
    }

    public static void Run()
    {
        int oldKills = 0, guardKills = 0, fields = 0;
        double guardFar = 0, guardTime = 0, maxAway = 0;   // guardFar: time more than 25 px away
        var away = new List<double>();
        for (int seed = 1; seed <= 6; seed++)
        {
            // the old Auto-attack: clicks all the time, never moves or turns
            var still = Arena(seed);
            double end = 900;
            while (still.Now < end) still.Apply(new WalkBrain.Cmd { AttackGate = true }, WalkBrain.TickMs / 1000.0);
            oldKills += still.Kills;

            // Auto-walk + Hunt + a route with only the marker where you want to stand
            var sim = Arena(seed);
            var map = new RouteMap();
            map.Pins.Add(new PointF(0, 0));
            map.Route.Add(0);
            var brain = new WalkBrain(new WalkBrain.Settings { Map = map, Hunt = true, DwellSeconds = 2, AttackAtStops = true });
            sim.OnTick = (_, dt) =>
            {
                guardTime += dt;
                double d = sim.DistTo(0, 0);
                away.Add(d);
                maxAway = Math.Max(maxAway, d);
                if (d > 25) guardFar += dt;
            };
            sim.Run(brain, end);
            guardKills += sim.Kills;
            fields++;
        }
        T.Check(guardKills >= oldKills * 2, "with knockback, Auto-walk + Hunt + 1 marker kills at least twice as much as standing still",
            $"{guardKills} vs {oldKills} kills in {fields} x 15 min");
        // Monsters come back 25-60 px around the marker, so chasing them goes that far; what matters is that it never
        // drifts off (the minimap shows markers about 128 px away; beyond that it would be lost).
        T.Check(maxAway <= 80, "it never drifts away from its marker (always within 80 px)", $"max {maxAway:0} px");
        away.Sort();
        Console.WriteLine($"        distance from the marker: median {away[away.Count / 2]:0} px, 90% {away[away.Count * 9 / 10]:0} px, max {maxAway:0} px");
        Console.WriteLine($"        (standing still {oldKills} kills, Auto-walk + Hunt + 1 marker {guardKills} kills, away from the marker {guardFar / guardTime:P0})");
    }
}
