using FluxFlow;

namespace FluxFlow.Tests;

static class MobBookTests
{
    static MobFinder.Bar B(float x, float y, int label, bool warm = false) => new(x, y, 1f, label, warm);

    public static void Run()
    {
        // ---------------------------------------------------------------- learning what each monster type is worth
        {
            var book = new MobBook();
            T.Check(book.Worth(57, false, 0) == null, "nothing learned: no opinion (hunting stays nearest-first)");
            book.Engage(57, false, 2.0, 2.0, 200);        // walking 2 s from 200 px away (until 2.0 s)...
            book.Engage(57, false, 3.0, 1.0, 0);          // ...then fighting 1 s (until 3.0 s)
            T.Check(book.Credit(10, 3.2), "XP right after fighting an Imp is credited to it");
            MobBook.Kind? impKind = book.Find(57, false);
            T.Check(impKind != null && impKind.Kills == 1 && impKind.Xp == 10 && Math.Abs(impKind.Seconds - 3) < 1e-9 &&
                    Math.Abs(impKind.FightSeconds - 1) < 1e-9, "Imp: 1 kill, 10 XP, 3 s spent, 1 s of it fighting",
                impKind == null ? "none" : $"{impKind.Kills} kills {impKind.Xp} xp {impKind.Seconds} s ({impKind.FightSeconds} s fighting)");
            T.Check(book.Worth(57, false, 0) == null, "after 1 kill the type is not trusted yet");

            book.Engage(56, false, 10.0, 1.0, 0);         // another Imp, a level higher (name 1 px narrower), already close
            book.Credit(10, 11.1);
            T.Check(book.Kinds.Count == 1, "56 px and 57 px names are the same monster type");
            var stats = book.Stats(57, false);
            T.Check(stats is { } st && Math.Abs(st.xpPerKill - 10) < 1e-9 && Math.Abs(st.secondsPerKill - 1) < 1e-9,
                "after 2 kills: 10 XP per kill, 1 s of fighting per kill", stats?.ToString() ?? "null");
            // walking: 2 s for 200 px measured, plus the starting guess of 3 s for 600 px -> 5 s / 800 px
            T.Check(Math.Abs(book.WalkPerPx - 5.0 / 800) < 1e-9, "walking speed learned from the approach", $"{book.WalkPerPx:0.00000} s/px");
            double? near = book.Worth(57, false, 0), far = book.Worth(57, false, 400);
            T.Check(near is double n && Math.Abs(n - 10.0) < 1e-6 && far is double f && Math.Abs(f - 10.0 / (1 + 400 * 5.0 / 800)) < 1e-6,
                "an Imp in reach is worth 10 XP/s, one 400 px away less (the walk counts)", $"{near:0.00} / {far:0.00}");

            book.Engage(107, true, 20.0, 2.0, 0);
            book.Credit(60, 22.1);
            T.Check(book.Kinds.Count == 2 && book.Find(107, true)?.Xp == 60, "the Demon Brute is a type of its own");
            T.Check(book.Worth(107, true, 0) == book.Worth(57, false, 0),
                "a type with 1 kill counts as good as the best known one, so it gets tried");
            book.Engage(107, true, 25.0, 2.0, 0);
            book.Credit(60, 25.5);
            T.Check(book.Worth(107, true, 0) > book.Worth(57, false, 0) && book.Worth(0, false, 0) == book.Worth(57, false, 0),
                "a monster whose name can't be measured (at the screen edge) counts as the worst known type, not the best",
                $"unmeasured {book.Worth(0, false, 0):0.0}, imp {book.Worth(57, false, 0):0.0}, brute {book.Worth(107, true, 0):0.0}");
            book.Engage(57, true, 30.0, 1.0, 0);
            T.Check(book.Kinds.Count == 3, "same width but other name colour: another type");

            T.Check(!book.Credit(25, 40.0), "XP long after going for anything is not credited (it came from something else)");

            // The XP bar is read twice a second, so XP for a kill can arrive when the walker is already on its way to
            // the next monster. It belongs to the monster that was just fought, not the one being walked to.
            book.Engage(57, false, 50.0, 1.0, 0);         // fighting an Imp until 50.0
            book.Engage(107, true, 50.5, 0.5, 220);       // the Imp died: walking to a Brute
            long impXp = book.Find(57, false)!.Xp, bruteXp = book.Find(107, true)!.Xp;
            book.Credit(10, 50.6);
            T.Check(book.Find(57, false)!.Xp == impXp + 10 && book.Find(107, true)!.Xp == bruteXp,
                "XP that arrives on the way to the next monster goes to the one just fought");
            book.Engage(0, false, 41.0, 1.0, 0);
            T.Check(book.Kinds.Count == 3 && !book.Credit(5, 41.2), "a name that couldn't be measured teaches nothing");
            T.Check(!book.Credit(0, 30.5), "no XP, nothing credited");
        }
        {
            // a monster that never dies (a boss, or one we can't hit) must not stay "worth a try" for ever
            var book = new MobBook();
            book.Engage(57, false, 0, 1, 0); book.Credit(10, 0.5);
            book.Engage(57, false, 5, 1, 0); book.Credit(10, 5.5);
            for (int i = 0; i < 50; i++) book.Engage(80, false, 10 + i, 1.0, 0);
            T.Check(book.Worth(80, false, 0) == 0, "after 45 s without kills a type is worth 0", book.Worth(80, false, 0)?.ToString() ?? "null");
        }
        {
            var book = new MobBook();
            book.Engage(57, false, 0, 1, 300); book.Engage(57, false, 1, 1, 0); book.Credit(10, 2.1);
            book.Engage(57, false, 5, 1, 0); book.Credit(12, 6.1);
            var copy = new MobBook(book.Export());
            T.Check(copy.Worth(57, false, 100) is double r && r == book.Worth(57, false, 100) && copy.WalkPerPx == book.WalkPerPx,
                "what was learned is kept when saved and loaded");
            copy.Clear();
            T.Check(copy.Kinds.Count == 0 && copy.Worth(57, false, 0) == null, "reset forgets everything");
        }

        // ---------------------------------------------------------------- choosing which monster to go for
        static MobFinder.Bar? Pick(Func<WalkBrain, MobFinder.Bar, double?>? worth, params MobFinder.Bar[][] frames)
        {
            var cfg = new WalkBrain.Settings { Hunt = true };
            var brain = new WalkBrain(cfg);
            if (worth != null) cfg.Worth = b => worth(brain, b);
            double now = 0;
            foreach (var bars in frames)
            {
                brain.Step(new WalkBrain.Obs { Now = now, HaveHeading = true, Heading = 0, Bars = bars });
                now += 0.16;
            }
            return brain.Target;
        }
        // Imps: 10 XP in 1 s of fighting. Brutes: 60 XP in 2 s. Walking: 1 s per 50 px.
        static double? Worth(WalkBrain br, MobFinder.Bar b) =>
            b.LabelWidth == 57 ? 10 / (1 + br.DistToReach(b) / 50) : b.LabelWidth == 107 ? 60 / (2 + br.DistToReach(b) / 50) : null;

        var imp = B(1300, 600, 57);
        var brute = B(900, 450, 107, true);
        T.Check(Pick(null, new[] { imp, brute }) == imp, "smart hunting off: the nearest monster (as before)");
        T.Check(Pick(Worth, new[] { imp, brute }) == brute, "smart hunting on: the Brute, worth more even with the walk");
        var farBrute = B(900, 200, 107, true);
        T.Check(Pick(Worth, new[] { imp, farBrute }) == imp, "a better monster far away is not worth the walk");
        var unknown = B(1500, 610, 72);
        T.Check(Pick(Worth, new[] { imp, unknown }) == unknown, "a type it hasn't measured yet gets tried, to learn it");
        T.Check(Pick(Worth, new[] { B(1230, 300, 57) }) is MobFinder.Bar only && only.LabelWidth == 57, "with one monster, that one");

        var fighting = B(1240, 640, 57);
        T.Check(Pick(Worth, new[] { fighting }, new[] { fighting, brute }, new[] { fighting, brute }) == fighting,
            "it never walks away from a monster it is already fighting");
        var impFar = B(1240, 380, 57);
        T.Check(Pick(Worth, new[] { impFar }, new[] { impFar, brute }) == brute,
            "on the way to an Imp, a much better Brute that shows up is taken instead");

        // ---------------------------------------------------------------- in the pretend world: does it pay off?
        // Many fields, 10 minutes each: 6 Imps (10 XP, 1 s to kill) and 2 Brutes (60 XP, 2 s to kill) per field. One
        // field alone is too random (sometimes the player wanders off and finds nothing for minutes), so the total counts.
        static (long xp, int kills, bool learned, int both, int bruteChosen) Field(int seed, bool smart)
        {
            var sim = new WalkSim { X = 0, Y = 0, Heading = 0, Rng = new Random(seed * 3) };
            var rng = new Random(seed);
            for (int i = 0; i < 8; i++)
            {
                double a = rng.NextDouble() * 2 * Math.PI, r = 20 + rng.NextDouble() * 40;
                sim.Mobs.Add((Math.Cos(a) * r, Math.Sin(a) * r, 1.0, 0));
                sim.MobKinds.Add(i % 4 == 0 ? (107, true, 60, 2.0) : (57, false, 10, 1.0));
            }
            var book = new MobBook();
            var cfg = new WalkBrain.Settings { Hunt = true };
            var brain = new WalkBrain(cfg);
            if (smart) cfg.Worth = b => book.Worth(b.LabelWidth, b.LabelWarm, brain.DistToReach(b));
            long lastXp = 0;
            int both = 0, bruteChosen = 0;
            sim.OnTick = (br, dt) =>
            {
                var seen = sim.VisibleBars();
                if (seen.Any(b => b.LabelWidth == 57 && b.TopY <= 900) && seen.Any(b => b.LabelWidth == 107 && b.TopY <= 900))
                {
                    both++;
                    if (br.Target is MobFinder.Bar tg && tg.LabelWidth == 107) bruteChosen++;
                }
                if (br.Chasing is MobFinder.Bar t) book.Engage(t.LabelWidth, t.LabelWarm, sim.Now, dt, br.DistToReach(t));
                if (sim.Xp > lastXp) { book.Credit(sim.Xp - lastXp, sim.Now); lastXp = sim.Xp; }
            };
            sim.Run(brain, 600);
            bool learned = book.Stats(107, true) is { } bs && book.Stats(57, false) is { } ist &&
                           bs.xpPerKill / bs.secondsPerKill > ist.xpPerKill / ist.secondsPerKill * 1.5;
            return (sim.Xp, sim.Kills, learned, both, bruteChosen);
        }
        long plainXp = 0, smartXp = 0;
        int plainKills = 0, smartKills = 0, learnedRight = 0, fields = 0, plainBoth = 0, plainBrute = 0, smartBoth = 0, smartBrute = 0;
        for (int seed = 1; seed <= 160; seed++)
        {
            var p = Field(seed, false);
            var q = Field(seed, true);
            plainXp += p.xp; plainKills += p.kills;
            smartXp += q.xp; smartKills += q.kills;
            if (q.learned) learnedRight++;
            plainBoth += p.both; plainBrute += p.bruteChosen;
            smartBoth += q.both; smartBrute += q.bruteChosen;
            fields++;
        }
        T.Check(learnedRight >= fields * 3 / 4, "it learns that Brutes give more XP per fighting second than Imps", $"in {learnedRight} of {fields} fields");
        double smartShare = smartBrute / (double)Math.Max(1, smartBoth), plainShare = plainBrute / (double)Math.Max(1, plainBoth);
        T.Check(smartShare >= 0.75, "when Imps and Brutes are both in sight it goes for the Brute most of the time",
            $"smart {smartShare:P0} of {smartBoth} moments, nearest-first {plainShare:P0}");
        // It used to earn more (+6 to +12% over these fields). Since V2 beta 8 hunting looks round after each kill for the
        // next monster, which helps nearest-first a lot more (+39% XP here, smart +24%): the nearest one is found at once,
        // the better one is often further off. Looking all the way round first and then going for the best one seen
        // measured -12%. So smart hunting now only has to choose the better monster and not cost much XP.
        T.Check(smartXp >= plainXp * 0.9, $"smart hunting earns about as much XP as nearest-first over {fields} fields (at least 90%)",
            $"smart {smartXp} XP ({smartKills} kills) vs nearest-first {plainXp} XP ({plainKills} kills), +{(smartXp / (double)plainXp - 1):P0}");
        Console.WriteLine($"        (smart {smartXp} XP vs nearest-first {plainXp} XP: +{(smartXp / (double)plainXp - 1):P0}; Brute chosen {smartShare:P0} vs {plainShare:P0})");
    }
}
