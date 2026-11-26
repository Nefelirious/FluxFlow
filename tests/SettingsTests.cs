using FluxFlow;

namespace FluxFlow.Tests;

static class SettingsTests
{
    // A settings file as V1.5 writes it: every field, PascalCase, indented.
    const string V15File = """
    {
      "PlaceId": "123456",
      "DelaySeconds": 9,
      "AfkMinutes": 4,
      "AfkAction": 2,
      "AfkKey": 70,
      "FishLeadMs": 55,
      "FishCastKey": 1,
      "FishReelKey": 1,
      "KeepAwake": true,
      "CheckUpdates": false,
      "TrayOnMinimize": true,
      "SaverOn": true,
      "SaverLevel": 1,
      "AttackClicksPerSecond": 12,
      "Skills": [
        { "On": true, "Key": 49, "CooldownSeconds": 7 },
        { "On": false, "Key": 69, "CooldownSeconds": 30 }
      ],
      "XpCounterOn": true,
      "StuckAlertOn": true,
      "StuckMinutes": 6,
      "StuckNoXpOn": true,
      "StuckNoXpMinutes": 8,
      "AlertBeep": true,
      "AlertPingUserId": "99887766",
      "AlertWebhookProtected": "AQAAAN-secret",
      "RejoinOn": true,
      "ReportOn": true,
      "ReportMinutes": 30,
      "AlertScreenshot": false,
      "Routes": [
        { "Name": "Forest", "Pins": [1,2,3,4,5,6,7,8], "Order": [0,1,2,3], "ScanX": 10.5, "ScanY": 20.5, "Mode": 1, "DwellSeconds": 2, "Hunt": true, "StatXp": 5000, "StatSeconds": 120.5 },
        { "Name": "Cave", "Pins": [1,1,2,2,3,3,4,4], "Order": [3,2,1,0], "ScanX": null, "ScanY": null, "Mode": 0, "DwellSeconds": 3, "Hunt": false, "StatXp": 0, "StatSeconds": 0 }
      ],
      "ActiveRoute": 1,
      "RoutePins": [],
      "RouteOrder": [],
      "WalkMode": 1,
      "WalkDwellSeconds": 2,
      "WalkHunt": true,
      "WalkAttack": true,
      "WalkReachPx": 5,
      "WalkStopBarY": 640,
      "WalkAimX": 1240,
      "WalkSmartHunt": true,
      "MobBook": {
        "Kinds": [
          { "Width": 40, "Warm": false, "Kills": 3, "Xp": 300, "Seconds": 20, "FightSeconds": 8, "Samples": 3 },
          { "Width": 60, "Warm": true, "Kills": 2, "Xp": 900, "Seconds": 30, "FightSeconds": 12, "Samples": 2 }
        ],
        "WalkSeconds": 100,
        "WalkPx": 5000
      }
    }
    """;

    public static void Run()
    {
        var s = Settings.FromJson(V15File);
        T.Check(s.PlaceId == "123456" && s.DelaySeconds == 9 && s.AlertWebhookProtected == "AQAAAN-secret" && s.WalkStopBarY == 640, "V1.5 values are read");
        T.Check(s.MobBook != null && s.MobBook.Kinds.Count == 2 && s.Routes.Count == 2 && s.Routes[0].StatXp == 5000, "MobBook and routes are read");
        s.Normalize();
        T.Check(s.Skills.Count == 6 && s.Skills[1].Key == 0x45 && s.Skills[5].Key == 0x36 && !s.Skills[5].On, "6 skill slots, saved ones kept");
        T.Check(s.Skills[0].On && s.Skills[0].CooldownSeconds == 7 && s.Skills[5].CooldownSeconds == 10, "saved skill values kept, new slots get a 10 s cooldown");
        T.Check(s.Routes.Count == RouteStore.SlotCount && s.Routes[1].Pins.Count == 8 && s.ActiveRoute == 1, "routes kept");
        T.Check(s.Routes[0].Name == "Forest" && s.Routes[2].Name == "Route 3", "route names kept, empty slot named");
        T.Check(s.Theme == 0, "a V1.5 file opens in dark");
        var again = Settings.FromJson(s.ToJson());
        T.Check(again.ToJson() == s.ToJson(), "load -> save -> load changes nothing");
        T.Check(!s.ToJson().Contains("LaunchPrivate") && !s.ToJson().Contains("FishAutoCast") && !s.ToJson().Contains("LaunchJob"), "launch links and auto-cast are not saved");
        T.Check(Settings.FromJson("{oops").PlaceId == "" && Settings.FromJson("{\"NewThing\":1}").DelaySeconds == 6, "a broken or newer file gives defaults");

        // normalising an empty / old file
        var e = new Settings();
        e.AfkKey = 0;
        e.Normalize();
        T.Check(e.AfkKey == 0x20, "AfkKey 0 becomes Space");
        T.Check(e.Skills.Count == 6 && e.Skills[0].Key == 0x31 && e.Skills[3].Key == 0x34 && e.Skills.All(k => k.CooldownSeconds == 10 && !k.On), "empty skills: 6 slots on keys 1..6, off");
        T.Check(e.Routes.Count == RouteStore.SlotCount && e.ActiveRoute == 0, "empty routes: all slots exist");

        // V1.3 single route moves into slot 1, and the old lists are emptied
        var old = new Settings { RoutePins = new() { 1f, 2f, 3f, 4f }, RouteOrder = new() { 0, 1 }, WalkMode = 1, WalkDwellSeconds = 5, WalkHunt = true };
        old.Normalize();
        T.Check(old.Routes[0].Pins.Count == 4 && old.Routes[0].Mode == 1 && old.Routes[0].DwellSeconds == 5 && old.Routes[0].Hunt, "V1.3 route becomes slot 1");
        T.Check(old.RoutePins.Count == 0 && old.RouteOrder.Count == 0, "old route lists are emptied");

        // active route is clamped; Normalize twice changes nothing
        var c = new Settings { ActiveRoute = 9 };
        c.Normalize();
        T.Check(c.ActiveRoute == RouteStore.SlotCount - 1, "ActiveRoute is clamped high");
        c.ActiveRoute = -4;
        c.Normalize();
        T.Check(c.ActiveRoute == 0, "ActiveRoute is clamped low");
        string once = s.ToJson();
        s.Normalize();
        T.Check(s.ToJson() == once, "Normalize is idempotent");

        // the new Theme field is saved and read back
        var t = Settings.FromJson("{\"Theme\":2}");
        T.Check(t.Theme == 2 && Settings.FromJson(t.ToJson()).Theme == 2, "Theme round-trips");

        SaveTests(s);
    }

    /// <summary>Saving goes through a temp file next to settings.json and then replaces it in one step.</summary>
    static void SaveTests(Settings s)
    {
        string dir = Path.Combine(Path.GetTempPath(), "fluxflow-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            string temp = path + ".tmp";

            s.SaveTo(path);   // no file yet
            T.Check(File.Exists(path) && !File.Exists(temp), "first save writes the file and leaves no temp file");
            T.Check(Settings.LoadFrom(path).ToJson() == s.ToJson(), "save -> load round-trips (routes, mob book, skills, webhook blob)");

            s.Routes[0].Name = "Purgatory";
            s.SaveTo(path);   // over an existing file
            T.Check(Settings.LoadFrom(path).Routes[0].Name == "Purgatory" && !File.Exists(temp), "a second save replaces the file");

            File.WriteAllText(temp, "{half a fi");   // left behind by a crash in the middle of a save
            T.Check(Settings.LoadFrom(path).Routes[0].Name == "Purgatory", "a leftover temp file doesn't change what is loaded");
            s.Routes[0].Name = "Forest";
            s.SaveTo(path);
            T.Check(Settings.LoadFrom(path).Routes[0].Name == "Forest" && !File.Exists(temp), "the next save writes over a leftover temp file");

            File.Delete(path);
            File.WriteAllText(temp, "{half a fi");
            var fresh = Settings.LoadFrom(path);
            T.Check(fresh.DelaySeconds == 6 && fresh.Routes.Count == RouteStore.SlotCount, "only a leftover temp file: defaults, no error");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp folder */ }
        }
    }
}
