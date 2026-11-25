using FluxFlow;

namespace FluxFlow.Tests;

static class XpTests
{
    static readonly DateTime T0 = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    // Feeds a reading twice (the tracker only believes a number it saw twice in a row).
    static void Feed(XpTracker t, long cur, long max, DateTime at)
    {
        t.Feed(cur, max, at);
        t.Feed(cur, max, at.AddMilliseconds(500));
    }

    public static void Run()
    {
        // "No XP for a while": how long since XP last came in, counted from when farming started at the earliest.
        {
            var t = new XpTracker();
            Feed(t, 1000, 50_000, T0);                                   // first reading: no XP gained yet
            T.Check(XpTracker.QuietFor(T0.AddMinutes(3), t.Get(T0.AddMinutes(3)), T0) is TimeSpan q0 && Math.Abs(q0.TotalMinutes - 3) < 0.05,
                "no XP since the first reading: quiet for 3 min");
            Feed(t, 1500, 50_000, T0.AddMinutes(4));                      // a kill
            var s = t.Get(T0.AddMinutes(20));
            T.Check(s.LastGainAt is DateTime g && Math.Abs((g - T0.AddMinutes(4)).TotalSeconds) <= 1, "the time of the last XP gain is kept",
                s.LastGainAt?.ToString("HH:mm:ss") ?? "none");
            T.Check(XpTracker.QuietFor(T0.AddMinutes(20), s, T0) is TimeSpan q1 && Math.Abs(q1.TotalMinutes - 16) < 0.05,
                "16 min after the last kill: quiet for 16 min");
            T.Check(XpTracker.QuietFor(T0.AddMinutes(20), s, T0.AddMinutes(18)) is TimeSpan q2 && Math.Abs(q2.TotalMinutes - 2) < 0.05,
                "Auto-attack turned on 2 min ago: quiet counts from then, not from the old kill");
            Feed(t, 1400, 50_000, T0.AddMinutes(21));                     // XP went down (death penalty): not a gain
            T.Check(t.Get(T0.AddMinutes(22)).LastGainAt is DateTime g2 && Math.Abs((g2 - T0.AddMinutes(4)).TotalSeconds) <= 1,
                "XP going down doesn't count as XP coming in");
            Feed(t, 49_900, 50_000, T0.AddMinutes(25));
            Feed(t, 200, 60_000, T0.AddMinutes(26));                      // level up
            T.Check(t.Get(T0.AddMinutes(27)).LastGainAt is DateTime g3 && Math.Abs((g3 - T0.AddMinutes(26)).TotalSeconds) <= 1,
                "a level-up counts as XP coming in");
            T.Check(XpTracker.QuietFor(T0, new XpTracker().Get(T0), T0.AddMinutes(-30)) == null,
                "no reading of the XP line at all: no opinion (the counter can't see it)");
            t.Reset();
            T.Check(t.Get(T0.AddMinutes(30)).LastGainAt == null, "reset forgets the last gain");
        }

        // 1000 XP per minute for 20 minutes: 60,000 XP per hour, both overall and recently.
        {
            var t = new XpTracker();
            long cur = 100_000;
            for (int m = 0; m <= 20; m++) Feed(t, cur + m * 1000, 500_000, T0.AddMinutes(m));
            var s = t.Get(T0.AddMinutes(20).AddSeconds(1));
            T.Near(s.RecentPerHour, 60_000, 3_000, "steady 1000 XP/min reads about 60,000 XP per hour (recent)");
            T.Check(s.ToNextLevel == 500_000 - 120_000, "XP still needed for the next level", s.ToNextLevel.ToString());
            T.Check(s.NextLevelIn.HasValue && Math.Abs(s.NextLevelIn.Value.TotalMinutes - 380) < 25,
                "time to next level: 380,000 XP at 60,000/h is about 6 h 20 min", s.NextLevelIn?.ToString() ?? "none");
        }

        // A faster area after 15 minutes: the recent speed follows the new area, the session average lags behind.
        {
            var t = new XpTracker();
            long cur = 0;
            int min = 0;
            for (; min <= 15; min++) Feed(t, cur = min * 1000, 900_000, T0.AddMinutes(min));
            for (int k = 1; k <= 12; k++, min++) Feed(t, cur += 3000, 900_000, T0.AddMinutes(min));
            var s = t.Get(T0.AddMinutes(min - 1).AddSeconds(1));
            T.Near(s.RecentPerHour, 180_000, 12_000, "recent XP/h shows the new area (3000/min = 180,000/h)");
            T.Check(s.PerHour < 130_000, "the session average is lower (it includes the slow start)", s.PerHour.ToString("N0"));
        }

        // Nothing gained for 12 minutes: no recent speed and no time-to-level guess.
        {
            var t = new XpTracker();
            Feed(t, 5000, 100_000, T0);
            Feed(t, 9000, 100_000, T0.AddMinutes(1));
            Feed(t, 9000, 100_000, T0.AddMinutes(13));
            var s = t.Get(T0.AddMinutes(13).AddSeconds(1));
            T.Check(s.RecentPerHour == 0 && s.NextLevelIn == null, "no XP in the last 10 minutes: no speed, no time guess",
                $"{s.RecentPerHour:N0}/h, {s.NextLevelIn}");
        }

        // A level-up in between is counted in the speed.
        {
            var t = new XpTracker();
            Feed(t, 90_000, 100_000, T0);
            Feed(t, 98_000, 100_000, T0.AddMinutes(2));
            Feed(t, 6_000, 120_000, T0.AddMinutes(4)); // level-up: 2,000 to finish + 6,000 in the new level
            var s = t.Get(T0.AddMinutes(4).AddSeconds(1));
            T.Check(s.Gained == 16_000 && s.LevelUps == 1, "level-up counted", $"{s.Gained} gained, {s.LevelUps} level-ups");
            T.Near(s.RecentPerHour, 16_000 * 15, 20_000, "speed across a level-up (16,000 XP in 4 min)");
        }

        // Too little time to say anything yet.
        {
            var t = new XpTracker();
            Feed(t, 1000, 100_000, T0);
            Feed(t, 2000, 100_000, T0.AddSeconds(20));
            var s = t.Get(T0.AddSeconds(21));
            T.Check(s.RecentPerHour == 0, "no speed in the first minute", s.RecentPerHour.ToString());
        }
    }
}
