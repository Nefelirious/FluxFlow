using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FluxFlow;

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
