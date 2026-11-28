using System.Text.Json;

namespace FluxFlow;

enum SettingKind { Bool, Int, Choice, Text, Key }

/// <summary>What the page needs to know about one setting.</summary>
sealed record SettingDef(string Name, SettingKind Kind, int Min = 0, int Max = 0, int Step = 1, int MaxLength = 0, string[]? Choices = null);

/// <summary>
/// The one table of every setting the page can change: its name, what it accepts, and where it lives in <see cref="Settings"/>.
/// </summary>
static class SettingsSchema
{
    // Setter returns null when it worked, or one plain sentence when it could not.
    sealed record Entry(SettingDef Def, string Label, Func<Settings, object?> Get, Func<Settings, object, string?> Set);

    static readonly List<Entry> Entries = new();
    static readonly Dictionary<string, Entry> ByName = new();

    public static IReadOnlyList<SettingDef> All { get; }

    static void Add(SettingDef def, string label, Func<Settings, object?> get, Func<Settings, object, string?> set)
    {
        var e = new Entry(def, label, get, set);
        Entries.Add(e);
        ByName[def.Name] = e;
    }

    static void Bool(string name, string label, Func<Settings, bool> get, Action<Settings, bool> set) =>
        Add(new(name, SettingKind.Bool), label, s => get(s), (s, v) => { set(s, (bool)v); return null; });

    static void Int(string name, string label, int min, int max, Func<Settings, int> get, Action<Settings, int> set, int step = 1) =>
        Add(new(name, SettingKind.Int, min, max, step), label, s => get(s), (s, v) => { set(s, (int)v); return null; });

    static void Choice(string name, string label, string[] choices, Func<Settings, int> get, Action<Settings, int> set) =>
        Add(new(name, SettingKind.Choice, Choices: choices), label, s => get(s), (s, v) => { set(s, (int)v); return null; });

    static void Text(string name, string label, int maxLength, Func<Settings, string> get, Action<Settings, string> set) =>
        Add(new(name, SettingKind.Text, MaxLength: maxLength), label, s => get(s), (s, v) => { set(s, (string)v); return null; });

    static void Key(string name, string label, Func<Settings, int> get, Action<Settings, int> set) =>
        Add(new(name, SettingKind.Key), label, s => KeyNames.Label(get(s)), (s, v) => { set(s, (int)v); return null; });

    static SavedRoute? ActiveSlot(Settings s) =>
        s.Routes != null && s.ActiveRoute >= 0 && s.ActiveRoute < s.Routes.Count ? s.Routes[s.ActiveRoute] : null;

    static SettingsSchema()
    {
        Text("launch.place", "The place ID", 300, s => s.PlaceId, (s, v) => s.PlaceId = v);
        Text("launch.private", "The private server link", 500, s => s.LaunchPrivate, (s, v) => s.LaunchPrivate = v);
        Text("launch.job", "The job ID", 40, s => s.LaunchJob, (s, v) => s.LaunchJob = v);
        Int("launch.delay", "The launch delay", 3, 120, s => s.DelaySeconds, (s, v) => s.DelaySeconds = v);

        Int("afk.minutes", "Anti-AFK minutes", 1, 15, s => s.AfkMinutes, (s, v) => s.AfkMinutes = v);
        Choice("afk.action", "The Anti-AFK action", new[] { "Jump", "Step", "Custom key" }, s => s.AfkAction, (s, v) => s.AfkAction = v);
        Key("afk.key", "The Anti-AFK key", s => s.AfkKey, (s, v) => s.AfkKey = v);

        Bool("fish.autoCast", "Auto-cast", s => s.FishAutoCast, (s, v) => s.FishAutoCast = v);
        Choice("fish.castKey", "The cast key", new[] { "B", "E" }, s => s.FishCastKey, (s, v) => s.FishCastKey = v);
        Choice("fish.reelKey", "The reel key", new[] { "B", "E" }, s => s.FishReelKey, (s, v) => s.FishReelKey = v);
        Int("fish.lead", "The fishing lead", 0, 250, s => s.FishLeadMs, (s, v) => s.FishLeadMs = v);

        Choice("saver.level", "The saver level", new[] { "Light", "Strong" }, s => s.SaverLevel, (s, v) => s.SaverLevel = v);

        Int("attack.cps", "Clicks per second", 1, 20, s => s.AttackClicksPerSecond, (s, v) => s.AttackClicksPerSecond = v);
        for (int i = 0; i < Settings.SkillSlotCount; i++)
        {
            int n = i; // each setting keeps its own slot number
            Bool($"skill{n + 1}.on", $"Skill {n + 1}", s => s.Skills[n].On, (s, v) => s.Skills[n].On = v);
            Key($"skill{n + 1}.key", $"The key for skill {n + 1}", s => s.Skills[n].Key, (s, v) => s.Skills[n].Key = v);
            Int($"skill{n + 1}.cooldown", $"The cooldown of skill {n + 1}", 1, 600, s => s.Skills[n].CooldownSeconds, (s, v) => s.Skills[n].CooldownSeconds = v);
        }

        Choice("walk.mode", "The walk mode", new[] { "Loop", "Back and forth" }, s => s.WalkMode, (s, v) =>
        {
            s.WalkMode = v;
            if (ActiveSlot(s) is { } r) r.Mode = v;
        });
        Int("walk.dwell", "The wait at each stop", 0, 600, s => s.WalkDwellSeconds, (s, v) =>
        {
            s.WalkDwellSeconds = v;
            if (ActiveSlot(s) is { } r) r.DwellSeconds = v;
        });
        Bool("walk.hunt", "Hunt", s => s.WalkHunt, (s, v) =>
        {
            s.WalkHunt = v;
            if (ActiveSlot(s) is { } r) r.Hunt = v;
        });
        Bool("walk.attackToo", "Attack while walking", s => s.WalkAttack, (s, v) => s.WalkAttack = v);
        Bool("walk.smart", "Smart hunt", s => s.WalkSmartHunt, (s, v) => s.WalkSmartHunt = v);
        Bool("walk.avoidLava", "Back out of lava", s => s.WalkAvoidLava, (s, v) => s.WalkAvoidLava = v);
        Bool("walk.dash", "Dash", s => s.WalkDash, (s, v) => s.WalkDash = v);
        Key("walk.dashKey", "The dash key", s => s.WalkDashKey, (s, v) => s.WalkDashKey = v);
        Int("walk.dashEvery", "Dash at most every", 3, 30, s => s.WalkDashEvery, (s, v) => s.WalkDashEvery = v);
        Bool("walk.mouseTurn", "Turn with the mouse", s => s.WalkMouseTurn, (s, v) => s.WalkMouseTurn = v);
        Bool("walk.keepWeapon", "Take the weapon out again", s => s.WalkKeepWeapon, (s, v) => s.WalkKeepWeapon = v);
        Key("walk.weaponKey", "The weapon key", s => s.WalkWeaponKey, (s, v) => s.WalkWeaponKey = v);
        Bool("walk.keepSprint", "Keep sprint on", s => s.WalkKeepSprint, (s, v) => s.WalkKeepSprint = v);
        Key("walk.sprintKey", "The sprint key", s => s.WalkSprintKey, (s, v) => s.WalkSprintKey = v);
        Int("walk.stopY", "The stop line", 450, 760, s => s.WalkStopBarY, (s, v) => s.WalkStopBarY = v, 5);
        Int("walk.aimX", "The aim position", 1000, 1400, s => s.WalkAimX, (s, v) => s.WalkAimX = v, 10);
        Int("walk.reach", "The reach", 1, 20, s => s.WalkReachPx, (s, v) => s.WalkReachPx = v);

        Add(new("route.name", SettingKind.Text, MaxLength: 18), "The route name",
            s => ActiveSlot(s)?.Name ?? "",
            (s, v) =>
            {
                var r = ActiveSlot(s);
                if (r == null) return "There is no route to rename.";
                string name = (string)v;
                r.Name = name.Length == 0 ? $"Route {s.ActiveRoute + 1}" : name;
                return null;
            });

        Int("alerts.stuckMinutes", "The stuck alert minutes", 1, 60, s => s.StuckMinutes, (s, v) => s.StuckMinutes = v);
        Bool("alerts.noXp", "The no-XP alert", s => s.StuckNoXpOn, (s, v) => s.StuckNoXpOn = v);
        Int("alerts.noXpMinutes", "The no-XP alert minutes", 2, 120, s => s.StuckNoXpMinutes, (s, v) => s.StuckNoXpMinutes = v);
        Bool("alerts.beep", "The alert beep", s => s.AlertBeep, (s, v) => s.AlertBeep = v);
        Text("alerts.pingId", "The ping ID", 20, s => s.AlertPingUserId, (s, v) => s.AlertPingUserId = v);
        Bool("alerts.shot", "The alert picture", s => s.AlertScreenshot, (s, v) => s.AlertScreenshot = v);

        Int("report.minutes", "The report interval", 15, 240, s => s.ReportMinutes, (s, v) => s.ReportMinutes = v, 15);

        Choice("app.theme", "The theme", new[] { "Dark", "Light", "Same as Windows" }, s => s.Theme, (s, v) => s.Theme = v);
        Bool("app.keepAwake", "Keep awake", s => s.KeepAwake, (s, v) => s.KeepAwake = v);
        Bool("app.tray", "Minimize to the tray", s => s.TrayOnMinimize, (s, v) => s.TrayOnMinimize = v);
        Bool("app.checkUpdates", "Check for updates", s => s.CheckUpdates, (s, v) => s.CheckUpdates = v);

        All = Entries.Select(e => e.Def).ToList();
    }

    /// <summary>Checks the value and applies it. When it returns false nothing changed and <paramref name="error"/> is one plain sentence.</summary>
    public static bool TryApply(Settings s, string name, JsonElement value, out string error)
    {
        error = "";
        if (!ByName.TryGetValue(name, out var e)) { error = "That setting does not exist."; return false; }
        var d = e.Def;
        object? parsed;
        switch (d.Kind)
        {
            case SettingKind.Bool:
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) { error = $"{e.Label} must be on or off."; return false; }
                parsed = value.GetBoolean();
                break;
            case SettingKind.Int:
                {
                    string range = d.Step > 1 ? $"{d.Min} and {d.Max}, in steps of {d.Step}" : $"{d.Min} and {d.Max}";
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int v) || v < d.Min || v > d.Max || (v - d.Min) % d.Step != 0)
                    { error = $"{e.Label} must be between {range}."; return false; }
                    parsed = v;
                    break;
                }
            case SettingKind.Choice:
                {
                    int n = d.Choices!.Length;
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int v) || v < 0 || v >= n)
                    { error = $"{e.Label} must be one of the {n} choices."; return false; }
                    parsed = v;
                    break;
                }
            case SettingKind.Text:
                {
                    if (value.ValueKind != JsonValueKind.String) { error = $"{e.Label} must be text."; return false; }
                    string t = (value.GetString() ?? "").Trim();
                    if (t.Length > d.MaxLength) { error = $"{e.Label} must be at most {d.MaxLength} characters."; return false; }
                    if (name == "alerts.pingId" && !t.All(char.IsAsciiDigit)) { error = $"{e.Label} must be digits only."; return false; }
                    parsed = t;
                    break;
                }
            default: // Key
                if (value.ValueKind != JsonValueKind.String || !KeyNames.TryParseCode(value.GetString() ?? "", out int vk))
                { error = $"{e.Label} must be a key that can be used."; return false; }
                parsed = vk;
                break;
        }
        string? problem = e.Set(s, parsed!);
        if (problem != null) { error = problem; return false; }
        return true;
    }

    /// <summary>Every setting's current value: bool, int, or string (a key gives its label).</summary>
    public static Dictionary<string, object?> Export(Settings s) =>
        Entries.ToDictionary(e => e.Def.Name, e => e.Get(s));

    /// <summary>The table for the page's controls: name, kind, limits and choices.</summary>
    public static object Describe() =>
        Entries.Select(e => new
        {
            name = e.Def.Name,
            kind = e.Def.Kind.ToString().ToLowerInvariant(),
            min = e.Def.Min,
            max = e.Def.Max,
            step = e.Def.Step,
            maxLength = e.Def.MaxLength,
            choices = e.Def.Choices,
        }).ToList();
}
