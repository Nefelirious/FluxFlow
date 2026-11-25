using FluxFlow;

namespace FluxFlow.Tests;

static class ReportTests
{
    static XpTracker.Snapshot Snap(long gained, int levels, double hours, double perHour, double recent, long cur, long max, TimeSpan? next) =>
        new(gained, levels, TimeSpan.FromHours(hours), perHour, cur, max, true, recent, max - cur, next);

    public static void Run()
    {
        var now = new DateTime(2026, 11, 28, 14, 0, 0);
        string text = ProgressReport.Build(new ProgressReport.Input(
            now, Snap(1_234_567, 4, 5.2, 237_416, 98_000, 100_000, 400_000, TimeSpan.FromMinutes(130)), true,
            123_456, 2, TimeSpan.FromMinutes(60), new[] { "Auto-walk (Purgatory, hunting)", "Auto-attack" }, 2));
        T.Check(text.Contains("14:00"), "report has the time", text);
        T.Check(text.Contains("Last 60 min: +123,456 XP") && text.Contains("2 level-ups"), "report has the XP of the last period", text);
        T.Check(text.Contains("98,000 XP/h") && text.Contains("next level in 2 h 10 min"), "report has the speed and time to level", text);
        T.Check(text.Contains("+1,234,567 XP") && text.Contains("5:12"), "report has the session total and time", text);
        T.Check(text.Contains("Auto-walk (Purgatory, hunting), Auto-attack") && text.Contains("2 Roblox windows"), "report lists what runs", text);
        T.Check(text.Length < 1900, "report fits in one Discord message", text.Length.ToString());

        string off = ProgressReport.Build(new ProgressReport.Input(now, default, false, 0, 0, TimeSpan.FromMinutes(30),
            Array.Empty<string>(), 0));
        T.Check(off.Contains("XP counter is off") && off.Contains("No tool is running") && off.Contains("No Roblox window"),
            "report without XP counter, tools or Roblox says so", off);

        string waiting = ProgressReport.Build(new ProgressReport.Input(now, new XpTracker.Snapshot(), true, 0, 0,
            TimeSpan.FromMinutes(30), new[] { "Anti-AFK" }, 1));
        T.Check(waiting.Contains("no XP reading yet"), "XP counter on but nothing read yet", waiting);

        string one = ProgressReport.Build(new ProgressReport.Input(now, Snap(500, 1, 0.5, 1000, 0, 10, 20, null), true,
            500, 1, TimeSpan.FromMinutes(30), new[] { "Auto-fish" }, 1));
        T.Check(one.Contains("1 level-up") && !one.Contains("1 level-ups") && one.Contains("1 Roblox window") &&
                !one.Contains("1 Roblox windows"), "singular words for one", one);
        T.Check(one.Contains("no XP in the last 10 min"), "no recent speed is said plainly", one);
    }
}
