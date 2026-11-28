using System.Text.Json;
using FluxFlow;

namespace FluxFlow.Tests;

static class SchemaTests
{
    static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;

    // The page sends key codes; the export gives labels. Only plain letters, digits and Space can be turned back.
    static string? CodeFor(string label) =>
        label.Length == 1 && char.IsAsciiLetter(label[0]) ? "Key" + label.ToUpperInvariant() :
        label.Length == 1 && char.IsAsciiDigit(label[0]) ? "Digit" + label :
        label == "Space" ? "Space" : null;

    public static void Run()
    {
        var s = new Settings(); s.Normalize();
        T.Check(SettingsSchema.TryApply(s, "attack.cps", J("9"), out _) && s.AttackClicksPerSecond == 9, "a valid number is applied");
        T.Check(!SettingsSchema.TryApply(s, "attack.cps", J("21"), out string e1) && s.AttackClicksPerSecond == 9 && e1.Contains("1") && e1.Contains("20"), "out of range: refused, says the range", e1);
        T.Check(!SettingsSchema.TryApply(s, "attack.cps", J("\"9\""), out _) && !SettingsSchema.TryApply(s, "attack.cps", J("8.5"), out _), "wrong type or not whole: refused");
        T.Check(!SettingsSchema.TryApply(s, "report.minutes", J("50"), out _) && SettingsSchema.TryApply(s, "report.minutes", J("45"), out _), "report minutes go in steps of 15");
        T.Check(!SettingsSchema.TryApply(s, "nope.thing", J("true"), out _), "unknown names are refused");
        T.Check(SettingsSchema.TryApply(s, "skill3.key", J("\"KeyR\""), out _) && s.Skills[2].Key == 0x52 && (string)SettingsSchema.Export(s)["skill3.key"]! == "R", "keys come in as codes, go out as labels");
        T.Check(!SettingsSchema.TryApply(s, "skill3.key", J("\"Escape\""), out _) && s.Skills[2].Key == 0x52, "Escape is not a key you can bind");
        T.Check(SettingsSchema.TryApply(s, "alerts.pingId", J("\" 1234567890 \""), out _) && s.AlertPingUserId == "1234567890", "text is trimmed");
        T.Check(!SettingsSchema.TryApply(s, "alerts.pingId", J("\"12ab\""), out _), "the ping ID is digits only");
        T.Check(SettingsSchema.TryApply(s, "alerts.pingId", J("\"\""), out _) && s.AlertPingUserId == "", "the ping ID may be empty");
        T.Check(!SettingsSchema.TryApply(s, "alerts.pingId", J("\"123456789012345678901\""), out _), "the ping ID is at most 20 digits");
        T.Check(!SettingsSchema.TryApply(s, "fish.autoCast", J("1"), out _) && SettingsSchema.TryApply(s, "fish.autoCast", J("true"), out _) && s.FishAutoCast, "a switch needs true or false");
        T.Check(SettingsSchema.TryApply(s, "afk.action", J("2"), out _) && s.AfkAction == 2 && !SettingsSchema.TryApply(s, "afk.action", J("3"), out _) && !SettingsSchema.TryApply(s, "afk.action", J("-1"), out _), "choices are numbers inside the list");
        T.Check(!SettingsSchema.TryApply(s, "walk.stopY", J("452"), out _) && SettingsSchema.TryApply(s, "walk.stopY", J("455"), out _) && s.WalkStopBarY == 455, "stop line goes in steps of 5 from 450");

        s.ActiveRoute = 1;
        T.Check(SettingsSchema.TryApply(s, "walk.dwell", J("7"), out _) && s.WalkDwellSeconds == 7 && s.Routes[1].DwellSeconds == 7 && s.Routes[0].DwellSeconds != 7, "walk mode/wait/hunt also go into the active route slot");
        T.Check(SettingsSchema.TryApply(s, "walk.mode", J("1"), out _) && s.WalkMode == 1 && s.Routes[1].Mode == 1, "walk mode goes into the slot");
        T.Check(SettingsSchema.TryApply(s, "walk.hunt", J("true"), out _) && s.WalkHunt && s.Routes[1].Hunt, "walk hunt goes into the slot");
        T.Check(SettingsSchema.TryApply(s, "route.name", J("\"  \""), out _) && s.Routes[1].Name == "Route 2", "an empty route name becomes Route N");
        T.Check(!SettingsSchema.TryApply(s, "route.name", J("\"1234567890123456789\""), out _), "route names are at most 18 characters");

        s.ActiveRoute = 9;
        T.Check(SettingsSchema.TryApply(s, "walk.dwell", J("11"), out _) && s.WalkDwellSeconds == 11, "no active slot: the walk setting is still set");
        T.Check(!SettingsSchema.TryApply(s, "route.name", J("\"Cave\""), out string e2) && e2.Length > 0, "no active slot: route name is refused", e2);
        s.ActiveRoute = 1;

        var names = SettingsSchema.All.Select(d => d.Name).ToList();
        T.Check(names.Count == names.Distinct().Count() && names.Count == 60, "60 settings, no name twice", names.Count.ToString());
        var fresh = Settings.FromJson("{}"); fresh.Normalize();
        T.Check(!fresh.WalkAvoidLava && SettingsSchema.Export(fresh)["walk.avoidLava"] is false,
            "an older settings file walks straight through lava (Back out of lava starts off)");
        var ex = SettingsSchema.Export(fresh);
        T.Check(!fresh.WalkDash && ex["walk.dash"] is false && (string)ex["walk.dashKey"]! == "Q" && ex["walk.dashEvery"] is int every && every == 6,
            "an older settings file: Dash starts off, on the Q key, at most every 6 s");
        T.Check(fresh.WalkMouseTurn && ex["walk.mouseTurn"] is true, "an older settings file turns with the mouse (it falls back to the arrow keys by itself)");
        T.Check(ex["walk.keepWeapon"] is true && (string)ex["walk.weaponKey"]! == "1" && ex["walk.keepSprint"] is true && (string)ex["walk.sprintKey"]! == "Shift",
            "an older settings file: weapon and sprint kept on, on 1 and Shift");
        T.Check(!SettingsSchema.TryApply(s, "walk.dashEvery", J("2"), out _) && SettingsSchema.TryApply(s, "walk.dashEvery", J("8"), out _) && s.WalkDashEvery == 8,
            "dash every: 3 s at least");
        T.Check(SettingsSchema.Describe() is System.Collections.IEnumerable d && d.Cast<object>().Count() == 60, "describe lists every setting");
        var exported = SettingsSchema.Export(s);
        T.Check(names.All(exported.ContainsKey), "every setting is exported");
        var copy = new Settings(); copy.Normalize(); copy.ActiveRoute = 1;
        foreach (var (name, value) in exported)
        {
            bool isKey = SettingsSchema.All.First(x => x.Name == name).Kind == SettingKind.Key;
            object? send = value;
            if (isKey)
            {
                send = CodeFor((string)value!);
                if (send == null) continue;
            }
            T.Check(SettingsSchema.TryApply(copy, name, JsonSerializer.SerializeToElement(send), out string why), $"{name} round-trips", why);
        }
    }
}
