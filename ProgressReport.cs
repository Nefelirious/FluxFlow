using System.Globalization;
using System.Text;

namespace FluxFlow;

/// <summary>The text of the regular Discord progress report: what you gained, how fast, and what is running.</summary>
static class ProgressReport
{
    /// <param name="NowLocal">The time shown in the report.</param>
    /// <param name="Xp">The XP counter's numbers.</param>
    /// <param name="XpOn">Whether the XP counter is switched on.</param>
    /// <param name="GainedSinceLast">XP gained since the last report.</param>
    /// <param name="LevelUpsSinceLast">Level-ups since the last report.</param>
    /// <param name="SinceLast">Time since the last report (or since reports were switched on).</param>
    /// <param name="Running">The tools that are on, as short phrases.</param>
    /// <param name="RobloxWindows">How many Roblox windows are open.</param>
    public readonly record struct Input(DateTime NowLocal, XpTracker.Snapshot Xp, bool XpOn, long GainedSinceLast,
        int LevelUpsSinceLast, TimeSpan SinceLast, IReadOnlyList<string> Running, int RobloxWindows);

    static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public static string Build(Input i)
    {
        var sb = new StringBuilder();
        sb.Append(C, $"**FluxFlow report** ({i.NowLocal:HH:mm})\n");

        if (!i.XpOn)
        {
            sb.Append("XP counter is off (turn it on in the Progress page to see XP here).\n");
        }
        else if (!i.Xp.HasReading)
        {
            sb.Append("XP: no XP reading yet (the counter reads the EXP line while Roblox is in front).\n");
        }
        else
        {
            sb.Append(C, $"Last {Minutes(i.SinceLast)} min: +{i.GainedSinceLast.ToString("N0", C)} XP");
            if (i.LevelUpsSinceLast > 0) sb.Append(C, $", {Plural(i.LevelUpsSinceLast, "level-up")}");
            sb.Append('\n');

            if (i.Xp.RecentPerHour > 0)
            {
                sb.Append(C, $"Speed now: {i.Xp.RecentPerHour.ToString("N0", C)} XP/h");
                if (i.Xp.NextLevelIn is TimeSpan t) sb.Append(C, $", next level in {Duration(t)}");
                sb.Append('\n');
            }
            else
            {
                sb.Append("Speed now: no XP in the last 10 min.\n");
            }

            TimeSpan e = i.Xp.Elapsed;
            sb.Append(C, $"Session: +{i.Xp.Gained.ToString("N0", C)} XP in {(int)e.TotalHours}:{e.Minutes:00}, " +
                         $"{Plural(i.Xp.LevelUps, "level-up")}, EXP {i.Xp.Current.ToString("N0", C)} / {i.Xp.Max.ToString("N0", C)}\n");
        }

        sb.Append(i.Running.Count > 0 ? "Running: " + string.Join(", ", i.Running) : "No tool is running");
        sb.Append(i.RobloxWindows switch
        {
            0 => " · No Roblox window is open",
            1 => " · 1 Roblox window",
            _ => $" · {i.RobloxWindows} Roblox windows"
        });
        return sb.ToString();
    }

    static int Minutes(TimeSpan t) => Math.Max(1, (int)Math.Round(t.TotalMinutes));

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    static string Duration(TimeSpan t)
    {
        if (t.TotalHours >= 99) return "more than 99 h";
        if (t.TotalMinutes < 1) return "less than a minute";
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(int)t.TotalMinutes} min";
    }
}
