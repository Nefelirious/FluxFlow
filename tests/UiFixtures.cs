using FluxFlow;

namespace FluxFlow.Tests;

/// <summary>Sample messages for the page tests, built with the real record types and serializer so the page sees exactly what C# sends.</summary>
static class UiFixtures
{
    const string Version = "2.0.0", Label = "V2";

    static UiTool Off(string status = "Off.") => new(false, status, "off");
    static UiTool Ok(string status) => new(true, status, "ok");

    static UiTools AllOff() => new(Off(), Off(), Off(), Off(), Off("Switched off."), Off(), Off(), Off(), Off(), Off(), Off());

    static UiXp NoXp() => new(false, 0, 0, 0, 0, 0, 0, 0, null, 0);

    static UiUpdate NoUpdate() => new(false, false, null, null, false);

    static UiRoute EmptyRoute() => new(
        new List<UiRouteSlot> { new("Route 1", 0, 0), new("Route 2", 0, 0), new("Route 3", 0, 0) },
        0, new List<UiPoint>(), new List<int>(), null, false);

    static Dictionary<string, object?> DefaultSettings()
    {
        var s = new Settings();
        s.Normalize();
        return SettingsSchema.Export(s);
    }

    static UiState Base(Dictionary<string, object?> settings) => new(Version, Label, false, settings, AllOff(), NoXp(),
        new List<UiAccount>(), new UiLaunch(false, false), new List<UiWindow>(), new UiWalk(new List<UiMobKind>()),
        EmptyRoute(), NoUpdate());

    public static string Init() =>
        UiProtocol.Init(Version, Label, SettingsSchema.Describe(), UiActions.All, UiActions.Tools);

    public static string Idle() => UiProtocol.State(Base(DefaultSettings()));

    public static string Busy()
    {
        var s = new Settings();
        s.Normalize();
        s.Skills[0].On = true;
        s.Skills[0].Key = 0x51;
        s.Skills[0].CooldownSeconds = 6;

        var tools = AllOff() with
        {
            Attack = Ok("Attacking with 1 skill"),
            Walk = Ok("Chasing a monster · stop 2 of 4"),
            Xp = Ok("Counting EXP"),
        };
        var xp = new UiXp(true, 3_100_000, 2, 1_232_000, 1_240_000, 620_000, 1_000_000, 380_000, 8040, 9060);
        var accounts = new List<UiAccount>
        {
            new(1001, "bluefern_01", "<img src=x onerror=alert(1)>", true, 2, ""),
            new(1002, "mossy_pebble", "Abcdefghijklmnopqrstuvwx", true, 1, "ok"),
            new(1003, "quiet_lantern", "Quiet Lantern", false, 0, "expired"),
        };
        var windows = new List<UiWindow>
        {
            new(4120, "bluefern_01", 1_764_000_000_000),
            new(5236, null, 1_764_000_900_000),
        };
        var walk = new UiWalk(new List<UiMobKind>
        {
            new(107, true, 21, 4100, 2.6, "known"),
            new(57, false, 64, 3400, 1.1, "known"),
            new(88, false, 1, 0, 0, "learning"),
        });
        var route = new UiRoute(
            new List<UiRouteSlot> { new("Purgatory", 1_180_000, 3.2), new("Route 2", 0, 0), new("Route 3", 0, 0) },
            0,
            new List<UiPoint> { new(0.20f, 0.30f), new(0.35f, 0.25f), new(0.50f, 0.40f), new(0.62f, 0.55f), new(0.45f, 0.70f), new(0.28f, 0.60f) },
            new List<int> { 0, 2, 3, 5 },
            new UiPoint(0.50f, 0.50f), false);
        var update = new UiUpdate(true, false, "V2.1", "https://github.com/OWNER/FluxFlow/releases/tag/v2.1.0", false);

        return UiProtocol.State(new UiState(Version, Label, true, SettingsSchema.Export(s), tools, xp, accounts,
            new UiLaunch(false, false), windows, walk, route, update));
    }

    public static string Paused()
    {
        var tools = AllOff() with
        {
            Walk = new UiTool(true, "Waiting: it keeps getting stuck on something", "warn"),
            Xp = new UiTool(true, "Can't see the EXP line", "warn"),
            Stuck = Ok("Watching"),
            Report = Ok("Reporting"),
            Rejoin = Ok("Watching"),
        };
        return UiProtocol.State(Base(DefaultSettings()) with { Tools = tools, Launch = new UiLaunch(true, false) });
    }

    public static string Many()
    {
        var tools = new UiTools(Ok("On"), Ok("On"), Ok("On"), Ok("On"), Ok("Counting EXP"), Ok("On"), Ok("On"), Ok("On"), Ok("On"), Ok("On"), Ok("On"));
        var accounts = Enumerable.Range(1, 40)
            .Select(i => new UiAccount(2000 + i, $"player_{i:00}", $"Player {i}", i % 2 == 0, i % 4, i % 3 == 0 ? "ok" : ""))
            .ToList();
        var windows = Enumerable.Range(1, 12)
            .Select(i => new UiWindow(6000 + i, i % 3 == 0 ? null : $"player_{i:00}", 1_764_000_000_000 + i * 60_000L))
            .ToList();
        var xp = new UiXp(true, 3_100_000, 2, 1_232_000, 1_240_000, 620_000, 1_000_000, 380_000, 8040, 9060);
        return UiProtocol.State(Base(DefaultSettings()) with { Tools = tools, Accounts = accounts, Windows = windows, Xp = xp });
    }

    public static void Write(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "init.json"), Init());
        File.WriteAllText(Path.Combine(dir, "idle.json"), Idle());
        File.WriteAllText(Path.Combine(dir, "busy.json"), Busy());
        File.WriteAllText(Path.Combine(dir, "paused.json"), Paused());
        File.WriteAllText(Path.Combine(dir, "many.json"), Many());
    }
}
