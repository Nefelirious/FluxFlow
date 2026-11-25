namespace FluxFlow;

/// <summary>
/// Notices when Auto-fish or Auto-attack has quietly stopped doing anything while you're away, and raises an alert.
///
/// Auto-fish counts as stuck when it hasn't seen the minigame, reeled or cast for N minutes, or when the Roblox
/// window it was using has closed. Auto-attack counts as stuck when it hasn't clicked for N minutes.
/// And while Auto-attack or Auto-walk is on, no XP coming in for a while counts too (clicking at a wall all night
/// still clicks, so only the XP shows that nothing is dying).
/// The alert is sent once, then repeated as a reminder every 15 minutes (at most 3 times) so a long night
/// doesn't fill your phone. When the problem goes away it re-arms by itself.
///
/// Call Tick() every few seconds from the UI thread.
/// </summary>
sealed class StuckWatchdog
{
    const int ReminderEveryMinutes = 15;
    const int MaxReminders = 3;

    readonly AutoFisher _fisher;
    readonly AutoClicker _clicker;
    readonly Alerter _alerter;

    DateTime _lastAlertUtc;
    int _alertsSent;   // 0 = no alert for the current problem

    /// <summary>Whether the watchdog is switched on.</summary>
    public bool Enabled { get; set; }

    /// <summary>How long (minutes) Auto-fish / Auto-attack may do nothing before it counts as stuck.</summary>
    public int Minutes { get; set; } = 5;

    /// <summary>Status messages. Raised on the UI thread.</summary>
    public event Action<string>? Log;

    /// <summary>When set and running, Auto-walk is watched too, and Auto-attack is not (it clicks only when a monster is near).</summary>
    public AutoWalker? Walker { get; set; }

    /// <summary>Optional: makes a picture of the Roblox window with this process id, attached to the alert.</summary>
    public Func<int, byte[]?>? Screenshot { get; set; }

    /// <summary>Also alert when no XP comes in for <see cref="NoXpMinutes"/> while Auto-attack or Auto-walk is on.</summary>
    public bool NoXpOn { get; set; } = true;
    public int NoXpMinutes { get; set; } = 5;

    /// <summary>The XP counter's numbers, or null while the XP counter is off (then XP isn't watched).</summary>
    public Func<XpTracker.Snapshot?>? Xp { get; set; }

    DateTime? _farmingSince;   // when Auto-attack / Auto-walk was switched on (null = off)

    /// <summary>Turns a Roblox process id into the account's username (null if it isn't known).</summary>
    public Func<int, string?>? ResolveAccount { get; set; }

    public StuckWatchdog(AutoFisher fisher, AutoClicker clicker, Alerter alerter)
    {
        _fisher = fisher;
        _clicker = clicker;
        _alerter = alerter;
    }

    public void Tick()
    {
        bool farming = _clicker.IsRunning || Walker is { IsRunning: true };
        if (!farming) _farmingSince = null;
        else _farmingSince ??= DateTime.UtcNow;

        (string Text, int Pid)? found = Enabled ? FindProblem() : null;

        if (found == null)
        {
            if (_alertsSent > 0 && Enabled)
                Log?.Invoke("Stuck alert: everything is working again.");
            _alertsSent = 0;
            return;
        }

        DateTime now = DateTime.UtcNow;
        bool first = _alertsSent == 0;
        bool reminderDue = !first
                           && _alertsSent <= MaxReminders
                           && now - _lastAlertUtc >= TimeSpan.FromMinutes(ReminderEveryMinutes);
        if (!first && !reminderDue) return;

        _alertsSent++;
        _lastAlertUtc = now;

        // Name the Roblox account when we know which one it is. The name goes in `code marks` so Discord
        // doesn't turn underscores in usernames into italics.
        string? account = found.Value.Pid != 0 ? ResolveAccount?.Invoke(found.Value.Pid) : null;
        string text = (account != null ? $"`{account}`: " : "") + $"{found.Value.Text} ({DateTime.Now:HH:mm})";
        if (!first) text += $" Still not fixed (reminder {_alertsSent - 1} of {MaxReminders}).";

        _ = SendAsync(text, found.Value.Pid);
    }

    (string Text, int Pid)? FindProblem()
    {
        TimeSpan limit = TimeSpan.FromMinutes(Math.Max(1, Minutes));
        DateTime now = DateTime.UtcNow;

        if (_fisher.IsRunning)
        {
            // A closed window (crash, kick, you closed it) is worth knowing about straight away.
            if (_fisher.LockedWindowClosed)
                return ("The Roblox window Auto-fish was using has closed.", _fisher.FishingPid);

            TimeSpan quiet = now - _fisher.LastActivityUtc;
            if (quiet >= limit)
            {
                string why = _fisher.PauseReason.Length > 0
                    ? $"Auto-fish is paused: {_fisher.PauseReason}"
                    : "Roblox is in front, but Auto-fish saw no fishing minigame or Cast prompt (disconnected, out of bait or stuck?)";
                return ($"Auto-fish has done nothing for {(int)quiet.TotalMinutes} min. {why}.", _fisher.FishingPid);
            }
        }

        bool walking = Walker is { IsRunning: true };
        if (walking)
        {
            TimeSpan quiet = now - Walker!.LastActivityUtc;
            if (quiet >= limit)
            {
                string why = Walker.PauseReason.Length > 0 ? Walker.PauseReason : "it is switched on but nothing is moving";
                return ($"Auto-walk has done nothing useful for {(int)quiet.TotalMinutes} min: {why}.", Walker.LastPid);
            }
        }

        if (_clicker.IsRunning && !walking)   // while walking, the clicker rests whenever no monster is near
        {
            TimeSpan quiet = now - _clicker.LastActivityUtc;
            if (quiet >= limit)
            {
                string why = _clicker.PauseReason.Length > 0
                    ? $"Auto-attack is waiting: {_clicker.PauseReason}"
                    : "Auto-attack is switched on but nothing is being clicked";
                return ($"Auto-attack hasn't clicked for {(int)quiet.TotalMinutes} min. {why}.", _clicker.LastPid);
            }
        }

        if (NoXpOn && _farmingSince is DateTime since && Xp?.Invoke() is XpTracker.Snapshot xp &&
            XpTracker.QuietFor(now, xp, since) is TimeSpan noXp && noXp >= TimeSpan.FromMinutes(Math.Max(1, NoXpMinutes)))
        {
            string what = walking ? "Auto-walk" : "Auto-attack";
            return ($"No XP for {(int)noXp.TotalMinutes} min while {what} is on: nothing is dying (pushed into a wall or a corner, " +
                    "or no monsters in reach?).", walking ? Walker!.LastPid : _clicker.LastPid);
        }

        return null;
    }

    async Task SendAsync(string text, int pid)
    {
        try
        {
            Func<int, byte[]?>? shot = Screenshot;
            byte[]? picture = shot != null ? await Task.Run(() => shot(pid)) : null;
            string result = await _alerter.SendAsync(text, picture);
            Log?.Invoke($"Stuck alert sent ({result}): {text.Replace("`", "")}");
        }
        catch (Exception ex)
        {
            Log?.Invoke("Stuck alert couldn't be sent: " + ex.GetType().Name);
        }
    }
}
