using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FluxFlow;

static class AppPaths
{
    public static readonly string DataDir = Create();

    static string Create()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string dir = Path.Combine(root, "FluxFlow");
        string legacy = Path.Combine(root, "MultiRoblox");   // the folder from before the rename

        if (!Directory.Exists(dir) && Directory.Exists(legacy))
        {
            try
            {
                Directory.Move(legacy, dir);   // keeps saved accounts, settings and logs
            }
            catch
            {
                dir = legacy;   // couldn't move it (in use?): keep using the old folder so nothing is lost
            }
        }

        Directory.CreateDirectory(dir);
        return dir;
    }
}

/// <summary>A saved Roblox login. Cookie is plain text in memory, encrypted on disk.</summary>
sealed class Account
{
    public long UserId { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Cookie { get; set; } = "";
}

/// <summary>What is written to accounts.json (cookie is a DPAPI blob, base64).</summary>
sealed class StoredAccount
{
    public long UserId { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Cookie { get; set; } = "";
}

sealed class AccountStore
{
    // Deliberately still the original app name: this value is part of how saved logins are encrypted,
    // so changing it would make every saved account unreadable after the rename.
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MultiRoblox.v1");
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    readonly object _lock = new();
    readonly string _path = Path.Combine(AppPaths.DataDir, "accounts.json");

    public List<Account> Accounts { get; } = new();

    public AccountStore() => Load();

    void Load()
    {
        if (!File.Exists(_path)) return;

        try
        {
            var stored = JsonSerializer.Deserialize<List<StoredAccount>>(File.ReadAllText(_path)) ?? new();
            foreach (var s in stored)
            {
                try
                {
                    Accounts.Add(new Account
                    {
                        UserId = s.UserId,
                        Username = s.Username,
                        DisplayName = s.DisplayName,
                        Cookie = Unprotect(s.Cookie)
                    });
                }
                catch (CryptographicException)
                {
                    // Encrypted by another Windows user or machine: can't be read here, skip it.
                }
            }
        }
        catch (JsonException) { }
    }

    public void Save()
    {
        lock (_lock)
        {
            var stored = Accounts.Select(a => new StoredAccount
            {
                UserId = a.UserId,
                Username = a.Username,
                DisplayName = a.DisplayName,
                Cookie = Protect(a.Cookie)
            }).ToList();

            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(stored, Pretty));
            File.Move(tmp, _path, overwrite: true);   // atomic-ish replace
        }
    }

    /// <summary>Adds the account, or refreshes it if that Roblox user is already saved.
    /// Returns the instance that lives in the list.</summary>
    public Account Upsert(Account a)
    {
        lock (_lock)
        {
            var existing = Accounts.FirstOrDefault(x => x.UserId == a.UserId);
            if (existing == null)
            {
                Accounts.Add(a);
                existing = a;
            }
            else
            {
                existing.Username = a.Username;
                existing.DisplayName = a.DisplayName;
                existing.Cookie = a.Cookie;
            }
            Save();
            return existing;
        }
    }

    public void Remove(Account a)
    {
        lock (_lock)
        {
            Accounts.Remove(a);
            Save();
        }
    }

    static string Protect(string plain) => Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));

    static string Unprotect(string blob) => Encoding.UTF8.GetString(
        ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser));
}

/// <summary>Non-secret UI preferences.</summary>
sealed class Settings
{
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
    public string AlertWebhookProtected { get; set; } = "";
    public bool RejoinOn { get; set; } = false;         // start an account again when its window crashes or is disconnected
    public bool ReportOn { get; set; } = false;         // regular Discord progress report
    public int ReportMinutes { get; set; } = 60;        // how often
    public bool AlertScreenshot { get; set; } = true;   // add a picture of the Roblox window to alerts and reports   // Discord webhook address, encrypted for this Windows user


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
    public int WalkAimX { get; set; } = 1230;
    public bool WalkSmartHunt { get; set; } = false;      // go for the monsters worth the most XP per second (opt-in)
    public MobBook.Saved? MobBook { get; set; }           // what smart hunting has learned about monster types             // screen x where something straight ahead of the character shows

    public string GetWebhook() => Alerter.UnprotectSecret(AlertWebhookProtected);
    public void SetWebhook(string url) => AlertWebhookProtected = Alerter.ProtectSecret(url);

    static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
