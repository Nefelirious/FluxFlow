using System.Diagnostics;

namespace FluxFlow;

/// <summary>The Accounts and Windows pages: saved accounts, login checks, launching, and the running Roblox windows.</summary>
partial class MainForm
{
    readonly HashSet<long> _selected = new();                 // the ticked accounts (V1.5's row ticks)
    readonly Dictionary<long, string> _checks = new();        // login check result per account: "checking", "ok", "expired", "error"
    // Which Roblox window (process id) belongs to which account, for windows opened by this launcher.
    readonly Dictionary<int, (string Name, DateTime? Started)> _pidAccounts = new();
    readonly Dictionary<long, (Account Account, LaunchTarget Target)> _rejoinPlans = new();   // how each account was launched
    List<UiWindow> _windows = new();                          // the running Roblox windows, refreshed every 2 seconds
    CancellationTokenSource? _launchCts;
    bool _launching, _checking, _addingAccount;

    // =================================================================== accounts

    /// <summary>After adding or removing an account: ticks and check results of accounts that are gone are dropped.</summary>
    void PopulateAccounts()
    {
        var ids = _store.Accounts.Select(a => a.UserId).ToHashSet();
        _selected.RemoveWhere(id => !ids.Contains(id));
        foreach (long gone in _checks.Keys.Where(id => !ids.Contains(id)).ToList()) _checks.Remove(gone);
    }

    void SelectAccount(long userId, bool on)
    {
        if (!_store.Accounts.Any(a => a.UserId == userId)) return;
        if (on) _selected.Add(userId);
        else _selected.Remove(userId);
    }

    async Task AddAccountAsync()
    {
        if (_addingAccount) return;   // a second click while the login window is open
        _addingAccount = true;
        try
        {
            using var login = new LoginForm();
            if (login.ShowDialog(this) != DialogResult.OK || login.Cookie == null) return;

            SetStatus("Checking the new login...");
            try
            {
                var account = new Account { Cookie = login.Cookie };
                var user = await RobloxApi.GetUserAsync(account);
                if (user == null)
                {
                    Warn("Roblox didn't accept that login. Please try adding the account again.");
                    return;
                }

                account.UserId = user.Id;
                account.Username = user.Name;
                account.DisplayName = user.DisplayName;
                _store.Upsert(account);

                PopulateAccounts();
                SetStatus($"Added {user.Name}.");
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't add the account: " + ex.Message);
            }
        }
        finally
        {
            _addingAccount = false;
        }
    }

    async Task RemoveAccountAsync(long userId)
    {
        Account? account = _store.Accounts.FirstOrDefault(a => a.UserId == userId);
        if (account == null) return;

        string answer = await AskAsync("Remove account",
            $"Remove {account.Username} from this launcher?\n(This only forgets the saved login here.)", "question", "Yes", "No");
        if (answer != "Yes" || !_store.Accounts.Contains(account)) return;

        _store.Remove(account);
        PopulateAccounts();
        SetStatus($"Removed {account.Username}.");
    }

    async Task CheckLoginsAsync()
    {
        if (_checking) return;   // V1.5 greyed out the button while checking
        _checking = true;
        int expired = 0;

        try
        {
            foreach (Account account in _store.Accounts.ToList())
            {
                if (!_store.Accounts.Contains(account)) continue;   // removed while we were checking

                long id = account.UserId;
                _checks[id] = "checking";
                PushStateSoon();

                try
                {
                    var user = await RobloxApi.GetUserAsync(account);
                    if (!_store.Accounts.Contains(account)) continue;   // removed while we were waiting

                    if (user != null)
                    {
                        account.Username = user.Name;
                        account.DisplayName = user.DisplayName;
                        _checks[id] = "ok";
                    }
                    else
                    {
                        expired++;
                        _checks[id] = "expired";
                    }
                }
                catch (Exception ex)
                {
                    if (_store.Accounts.Contains(account)) _checks[id] = "error";
                    SetStatus($"Couldn't check {account.Username}: {ex.Message}");
                }

                await Task.Delay(600);   // be gentle with Roblox
            }

            _store.Save();
            SetStatus(expired > 0
                ? $"{expired} login(s) expired. Remove those accounts and add them again."
                : "Finished checking logins.");
        }
        finally
        {
            _checking = false;
        }
    }

    // =================================================================== launching

    async Task LaunchAsync()
    {
        if (_launching) return;   // a launch is already running

        string placeText = _settings.PlaceId, privateText = _settings.LaunchPrivate, jobText = _settings.LaunchJob;
        bool havePlaceBox = RobloxApi.TryParsePlaceId(placeText, out long boxPlace);

        string? job = string.IsNullOrWhiteSpace(jobText) ? null : jobText.Trim();
        if (job != null && !Guid.TryParse(job, out _))
        {
            Warn("The server (job) ID must be a GUID like 01af84de-4bca-413c-8361-ec23bfda85b2, or leave it empty.");
            return;
        }

        // Private server link (optional). It is only read here; nothing is sent to Roblox yet.
        PrivateServerTarget? priv = null;
        if (!string.IsNullOrWhiteSpace(privateText))
        {
            if (job != null)
            {
                Warn("Use either a private server link or a public server (job) ID, not both.");
                return;
            }

            if (!PrivateServerLink.TryParse(privateText, out priv, out string? parseError))
            {
                Warn(parseError ?? "Couldn't read that private server link.");
                return;
            }

            if (priv.ShareCode == null && priv.PlaceId == null && !havePlaceBox)
            {
                Warn("That private server code doesn't say which game it belongs to. Enter the game's Place ID as well.");
                return;
            }
        }
        else if (!havePlaceBox)
        {
            Warn("Enter a Place ID (digits) or paste a roblox.com/games/... link.");
            return;
        }

        string? note = null;

        var chosen = _store.Accounts.Where(a => _selected.Contains(a.UserId)).ToList();
        if (chosen.Count == 0)
        {
            Warn("Tick at least one account to launch.");
            return;
        }

        if (chosen.Count > 1 && !IsToolOn("multi"))
        {
            Warn("Turn on \"Allow multiple Roblox windows\" first (on the Windows page, with all Roblox windows closed).");
            return;
        }

        SaveSettings();   // V1.5 saved the place and the delay here

        _launchCts = new CancellationTokenSource();
        var ct = _launchCts.Token;
        int delay = _settings.DelaySeconds;
        SetLaunching(true);

        try
        {
            for (int i = 0; i < chosen.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var account = chosen[i];
                string prefix = $"[{i + 1}/{chosen.Count}] {account.Username}";

                var beforeList = RobloxApi.GetInstances();
                int before = beforeList.Count;
                var beforePids = beforeList.Select(x => x.Pid).ToHashSet();

                LaunchTarget target;
                if (priv == null)
                {
                    target = new LaunchTarget(boxPlace, job);
                }
                else if (priv.ShareCode != null)
                {
                    // New-style share link: each account opens it with its own login.
                    SetStatus($"{prefix}: opening the private server link...");
                    var resolved = await RobloxApi.ResolvePrivateShareLinkAsync(account, priv.ShareCode, ct);
                    if (!resolved.IsValid)
                        note = $"Roblox reports that private server link as \"{resolved.Status}\", so joining may fail.";
                    target = new LaunchTarget(resolved.PlaceId, LinkCode: resolved.LinkCode);
                }
                else
                {
                    target = new LaunchTarget(priv.PlaceId ?? boxPlace, LinkCode: priv.LinkCode, AccessCode: priv.AccessCode);
                }

                // The ticket is fetched last, right before launching, because it is short-lived.
                SetStatus($"{prefix}: getting a launch ticket...");
                string ticket = await RobloxApi.GetAuthTicketAsync(account, ct);

                SetStatus($"{prefix}: starting Roblox...");
                RobloxApi.Launch(ticket, target);
                _ = TrackNewWindowAsync(account, target, beforePids);   // remember which window is this account's

                if (i < chosen.Count - 1)
                {
                    SetStatus($"{prefix}: waiting for the window, then pausing {delay}s...");
                    await WaitForNewInstanceAsync(before, TimeSpan.FromSeconds(45), ct);
                    await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                }
            }

            SetStatus("All launches sent. Roblox may take a moment to open each window." +
                      (note != null ? " " + note : ""));
        }
        catch (OperationCanceledException)
        {
            SetStatus("Launch cancelled.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            SetStatus("Couldn't start Roblox.");
            Warn("Windows couldn't open Roblox. Is Roblox installed? Try launching any game from roblox.com once.");
        }
        catch (Exception ex)
        {
            SetStatus("Launch failed: " + ex.Message);
            Warn(ex.Message);
        }
        finally
        {
            SetLaunching(false);
            RefreshRunning();
        }
    }

    void SetLaunching(bool on)
    {
        _launching = on;
        PushStateSoon();
    }

    /// <summary>
    /// After launching an account, notice which new Roblox window appeared and remember it belongs to that account,
    /// so the stuck alert can say whose window it is. Windows opened outside this launcher stay unnamed.
    /// </summary>
    async Task TrackNewWindowAsync(Account account, LaunchTarget target, HashSet<int> pidsBefore)
    {
        string username = account.Username;
        // Auto-rejoin starts this account the same way again (a public server ID is left out: that server may be gone).
        _rejoinPlans[account.UserId] = (account, target with { JobId = null });
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(1000);

            var fresh = RobloxApi.GetInstances()
                .Where(x => !pidsBefore.Contains(x.Pid) && !_pidAccounts.ContainsKey(x.Pid))
                .OrderBy(x => x.Started ?? DateTime.MaxValue)
                .ToList();

            if (fresh.Count > 0)
            {
                _pidAccounts[fresh[0].Pid] = (username, fresh[0].Started);
                // the window's real start time: its Roblox log file is made right then
                _rejoin.Track(fresh[0].Pid, account.UserId, username, fresh[0].Started?.ToUniversalTime() ?? DateTime.UtcNow);
                return;
            }
        }
    }

    string? AccountNameForPid(int pid)
    {
        if (pid == 0 || !_pidAccounts.TryGetValue(pid, out var entry)) return null;

        try
        {
            using var process = Process.GetProcessById(pid);
            // The same number can be handed to a different program later; only trust it if it is the same window.
            if (entry.Started != null && Math.Abs((process.StartTime - entry.Started.Value).TotalSeconds) > 2)
                return null;
        }
        catch
        {
            // The window is gone (that is exactly when we want the name for the alert), so the saved name stands.
        }

        return entry.Name;
    }

    static async Task WaitForNewInstanceAsync(int before, TimeSpan timeout, CancellationToken ct)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            if (RobloxApi.GetInstances().Count > before) return;
            await Task.Delay(1000, ct);
        }
    }

    // =================================================================== running windows

    /// <summary>Every 2 seconds: the Roblox windows for the Windows page, keeping the PC awake, the tray icon's text.</summary>
    void RefreshRunning()
    {
        var list = RobloxApi.GetInstances().OrderBy(x => x.Started ?? DateTime.MaxValue).ToList();
        _windows = list.Select(x => new UiWindow(x.Pid, AccountNameForPid(x.Pid), UnixMs(x.Started))).ToList();

        UpdateKeepAwake();
        UpdateTrayText();
    }

    static long? UnixMs(DateTime? started)
    {
        if (started is not DateTime t) return null;
        try
        {
            return new DateTimeOffset(t).ToUnixTimeMilliseconds();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The page's Close button: only a window that really is a running Roblox window.</summary>
    async Task CloseWindowAsync(int pid)
    {
        if (!RobloxApi.GetInstances().Any(x => x.Pid == pid)) return;
        await CloseInstancesAsync(new List<int> { pid });
    }

    async Task CloseInstancesAsync(List<int> pids)
    {
        if (pids.Count == 0) return;
        foreach (int pid in pids) _rejoin.ClosedOnPurpose(pid);   // closed on purpose: auto-rejoin leaves it closed
        await Task.WhenAll(pids.Select(pid => Task.Run(() => RobloxApi.Close(pid))));
        RefreshRunning();
    }

    async Task CloseAllAsync()
    {
        var all = RobloxApi.GetInstances().Select(x => x.Pid).ToList();
        if (all.Count == 0) return;

        string answer = await AskAsync("Close Roblox windows",
            $"Close {all.Count} Roblox window(s)? Unsaved progress in those games will be lost.", "question", "Yes", "No");
        if (answer != "Yes") return;
        // The page's question doesn't block like V1.5's message box: close only those that are still Roblox windows
        // (a process number can be handed to another program once its window is gone).
        var still = RobloxApi.GetInstances().Select(x => x.Pid).ToHashSet();
        await CloseInstancesAsync(all.Where(still.Contains).ToList());
    }
}
