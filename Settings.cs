using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluxFlow;

/// <summary>One skill slot as saved in the settings file.</summary>
sealed class SkillSlot
{
    public bool On { get; set; }
    public int Key { get; set; }                 // System.Windows.Forms.Keys value
    public int CooldownSeconds { get; set; } = 10;
}

/// <summary>Non-secret UI preferences. This is the app's live model: the window reads and writes it.</summary>
sealed class Settings
{
    public const int SkillSlotCount = 6;

    public string PlaceId { get; set; } = "";
    public int DelaySeconds { get; set; } = 6;
    public int AfkMinutes { get; set; } = 5;
    public int AfkAction { get; set; } = 0;   // 0 = jump, 1 = step forward and back, 2 = custom key
    public int AfkKey { get; set; } = 0;      // System.Windows.Forms.Keys value used for the custom key (0 = not set yet)
    public int FishLeadMs { get; set; } = 40; // how far ahead auto-fish aims (milliseconds)
    public int FishCastKey { get; set; } = 0; // 0 = cast with B, 1 = cast with E
    public int FishReelKey { get; set; } = 0; // 0 = reel with B, 1 = reel with E
    public bool KeepAwake { get; set; } = true;       // keep the PC and screen awake while a tool is on
    public bool CheckUpdates { get; set; } = true;    // look for a new FluxFlow version on GitHub (it always asks first)
    public bool TrayOnMinimize { get; set; } = true;  // minimizing hides FluxFlow to the tray
    public bool SaverOn { get; set; } = false;   // background saver switched on
    public int SaverLevel { get; set; } = 0;     // 0 = light, 1 = strong
    public int AttackClicksPerSecond { get; set; } = 8;   // auto-attack speed (it is never saved as "on")
    public List<SkillSlot> Skills { get; set; } = new();  // auto-attack skill rotation (keys + cooldowns)
    public bool XpCounterOn { get; set; } = true;         // session XP counter reads the EXP line on screen
    public bool StuckAlertOn { get; set; } = false;       // stuck alert switched on
    public int StuckMinutes { get; set; } = 5;            // minutes of doing nothing before the alert
    public bool StuckNoXpOn { get; set; } = true;         // also alert when no XP comes in while farming
    public int StuckNoXpMinutes { get; set; } = 5;        // minutes without XP before that alert
    public bool AlertBeep { get; set; } = true;           // beep on this PC when an alert fires
    public string AlertPingUserId { get; set; } = "";    // Discord user ID to @mention in alerts (optional)
    public string AlertWebhookProtected { get; set; } = "";   // Discord webhook address, encrypted for this Windows user
    public bool RejoinOn { get; set; } = false;         // start an account again when its window crashes or is disconnected
    public bool ReportOn { get; set; } = false;         // regular Discord progress report
    public int ReportMinutes { get; set; } = 60;        // how often
    public bool AlertScreenshot { get; set; } = true;   // add a picture of the Roblox window to alerts and reports

    public int Theme { get; set; } = 0;                 // 0 = dark, 1 = light, 2 = same as Windows

    // ---- Auto-walk (the route is saved as flat lists so the file stays simple)
    public List<SavedRoute> Routes { get; set; } = new(); // saved routes, one per area (V1.4+)
    public int ActiveRoute { get; set; } = 0;             // which saved route is in use
    public List<float> RoutePins { get; set; } = new();   // V1.3's single route (only read once, to move it into Routes)
    public List<int> RouteOrder { get; set; } = new();
    public int WalkMode { get; set; } = 0;                // 0 = loop, 1 = back and forth
    public int WalkDwellSeconds { get; set; } = 3;        // wait at every stop
    public bool WalkHunt { get; set; } = false;           // chase monsters that are in sight
    public bool WalkAttack { get; set; } = true;          // turn on Auto-attack together with Auto-walk
    public int WalkReachPx { get; set; } = 4;             // a stop counts as reached this close (minimap pixels)
    public int WalkStopBarY { get; set; } = 625;          // chase until the monster's bar is this low on screen (2560x1440 scale)
    public int WalkAimX { get; set; } = 1230;             // screen x where something straight ahead of the character shows
    public bool WalkSmartHunt { get; set; } = false;      // go for the monsters worth the most XP per second (opt-in)
    public bool WalkAvoidLava { get; set; } = false;      // back out of lava and learn a way around (off: walk straight through)
    public bool WalkDash { get; set; } = false;           // press the dash key on long walks and to cross lava
    public int WalkDashKey { get; set; } = 0;             // System.Windows.Forms.Keys value (0 = not set yet: Q)
    public int WalkDashEvery { get; set; } = 6;           // at most this often (s): shadow about 3 s + cooldown about 3 s
    public bool WalkMouseTurn { get; set; } = true;       // turn the camera with the mouse (faster), if it follows it
    public bool WalkKeepWeapon { get; set; } = true;      // weapon (hotbar slot 1) put away (after dying): press its key
    public int WalkWeaponKey { get; set; } = 0;           // Keys value (0 = not set yet: 1)
    public bool WalkKeepSprint { get; set; } = true;      // walking clearly slower than usual (sprint off after dying): press sprint
    public int WalkSprintKey { get; set; } = 0;           // Keys value (0 = not set yet: Shift)
    public MobBook.Saved? MobBook { get; set; }           // what smart hunting has learned about monster types

    // ---- Not saved: they only live while the app runs
    [JsonIgnore] public string LaunchPrivate { get; set; } = "";   // private server link to launch with
    [JsonIgnore] public string LaunchJob { get; set; } = "";       // job id to launch into
    [JsonIgnore] public bool FishAutoCast { get; set; }            // auto-fish casts again by itself (never saved as "on")

    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

    /// <summary>Reads a settings file's text. A broken file gives defaults; unknown (newer) fields are ignored.</summary>
    public static Settings FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<Settings>(json) ?? new(); }
        catch { return new(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Pretty);

    /// <summary>Makes every list the right size and every value usable. Safe to run again and again.</summary>
    public void Normalize()
    {
        Skills ??= new();
        while (Skills.Count < SkillSlotCount) Skills.Add(new SkillSlot());
        for (int i = 0; i < SkillSlotCount; i++)
            if (Skills[i].Key == 0) Skills[i].Key = 0x31 + i;   // slot 1..6 start on keys 1..6

        Routes = RouteStore.Migrate(Routes, RoutePins, RouteOrder, WalkMode, WalkDwellSeconds, WalkHunt);
        RoutePins = new();    // moved into Routes
        RouteOrder = new();
        ActiveRoute = Math.Clamp(ActiveRoute, 0, Routes.Count - 1);

        if (AfkKey == 0) AfkKey = 0x20;   // Space
        if (WalkDashKey == 0) WalkDashKey = 0x51;   // Q
        if (WalkWeaponKey == 0) WalkWeaponKey = 0x31;   // 1
        if (WalkSprintKey == 0) WalkSprintKey = 0x10;   // Shift
    }

    public static Settings Load() => LoadFrom(FilePath);

    /// <summary>Reads a settings file (normalised). A missing or unreadable file gives defaults.</summary>
    public static Settings LoadFrom(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var s = FromJson(File.ReadAllText(path));
                s.Normalize();
                return s;
            }
        }
        catch { }
        var fresh = new Settings();
        fresh.Normalize();
        return fresh;
    }

    public void Save()
    {
        try { SaveTo(FilePath); }
        catch { }
    }

    /// <summary>
    /// Writes the settings so that a crash or power cut can never leave a half-written file: the new text goes into
    /// "&lt;file&gt;.tmp" next to it (flushed to the disk), which then replaces the file in one step. A .tmp left over
    /// from an earlier crash is simply written over. Throws when it can't write.
    /// </summary>
    public void SaveTo(string path)
    {
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(ToJson());
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }
        if (!File.Exists(path))
        {
            File.Move(temp, path, overwrite: true);
            return;
        }
        try
        {
            File.Replace(temp, path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Replace can be refused (another program holding the file a moment): a rename over it is still one step.
            File.Move(temp, path, overwrite: true);
        }
    }
}
