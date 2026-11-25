namespace FluxFlow;

/// <summary>
/// Decides when auto-rejoin starts an account again. It knows which Roblox windows FluxFlow started for which account,
/// and gets what the Roblox log files say. Two cases:
///  - The window is gone (crashed, or closed by Roblox) and you didn't leave the game yourself: start it again.
///  - The window is still open, but the log says the connection to the game ended and no game was joined since,
///    for a while (40 s): it is stuck on the "Disconnected" screen. Close it and start it again.
///    The wait matters: a teleport to another place (like a dimension) also ends the connection for a moment.
///  - Second check, in case Roblox changes its log text: the window is open, Roblox's presence service showed the account
///    in a game while this window was running, and for 3 minutes now it says it isn't. Close and start it again.
/// Windows you close from FluxFlow, or games you leave yourself, are not rejoined. At most 6 rejoins an hour per
/// account, so a server that keeps refusing can't make it loop forever.
/// Knows nothing about Windows, so it is tested on any computer.
/// </summary>
sealed class RejoinBrain
{
    public const int MaxPerHour = 6;
    public static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(40);
    public static readonly TimeSpan LoadingGrace = TimeSpan.FromSeconds(90);   // a new window needs time to join
    public static readonly TimeSpan NotInGameFor = TimeSpan.FromMinutes(3);
    static readonly TimeSpan MinGap = TimeSpan.FromSeconds(30);

    public enum Act { Rejoin, CloseAndRejoin, GiveUp }

    public readonly record struct Decision(Act Kind, int Pid, long UserId, string Name, string Why);

    sealed record Tracked(int Pid, long UserId, string Name, DateTime StartedUtc);

    readonly List<Tracked> _tracked = new();
    readonly HashSet<int> _closedOnPurpose = new();
    readonly Dictionary<long, List<DateTime>> _attempts = new();
    readonly Dictionary<long, DateTime> _gaveUpAt = new();

    /// <summary>A window FluxFlow started (or restarted) for this account.</summary>
    public void Track(int pid, long userId, string name, DateTime nowUtc)
    {
        _tracked.RemoveAll(t => t.Pid == pid);
        _tracked.Add(new Tracked(pid, userId, name, nowUtc));
    }

    /// <summary>The window is being closed from FluxFlow: don't bring it back.</summary>
    public void ClosedOnPurpose(int pid) => _closedOnPurpose.Add(pid);

    /// <summary>A rejoin was started for this account.</summary>
    public void Rejoined(long userId, DateTime nowUtc)
    {
        if (!_attempts.TryGetValue(userId, out var list)) _attempts[userId] = list = new();
        list.Add(nowUtc);
    }

    public bool IsTracked(int pid) => _tracked.Any(t => t.Pid == pid);

    /// <summary>Forgets windows that are already gone (call when auto-rejoin is switched on).</summary>
    public void ForgetGone(ISet<int> alive) => _tracked.RemoveAll(t => !alive.Contains(t.Pid));

    public List<Decision> Decide(DateTime nowUtc, ISet<int> alive, Func<long, LogState?> logFor,
        Func<long, PresenceInfo?>? presenceFor = null)
    {
        var result = new List<Decision>();
        foreach (Tracked t in _tracked.ToList())
        {
            LogState? log = logFor(t.UserId);
            if (log != null && log.CreatedUtc < t.StartedUtc.AddSeconds(-30)) log = null;   // an older window's log

            if (!alive.Contains(t.Pid))
            {
                _tracked.Remove(t);
                if (_closedOnPurpose.Remove(t.Pid)) continue;
                if (log?.LeftAt is DateTime left && (log.JoinedAt == null || left >= log.JoinedAt)) continue;   // you left
                AddIfAllowed(result, nowUtc, new Decision(Act.Rejoin, t.Pid, t.UserId, t.Name,
                    log?.Reason > 0 ? $"its window closed (disconnect reason {log.Reason})" : "its window closed or crashed"));
                continue;
            }

            if (nowUtc - t.StartedUtc < LoadingGrace) continue;
            if (log != null && log.DisconnectedAt is DateTime d && !log.InGame && nowUtc - d >= StuckAfter &&
                (log.LeftAt == null || log.LeftAt < d))
            {
                _tracked.Remove(t);
                AddIfAllowed(result, nowUtc, new Decision(Act.CloseAndRejoin, t.Pid, t.UserId, t.Name,
                    log.Reason > 0 ? $"it was disconnected (reason {log.Reason})" : "it was disconnected"));
                continue;
            }
            if (presenceFor?.Invoke(t.UserId) is PresenceInfo p && p.Type != Presence.InGame && p.Type != Presence.Unknown &&
                p.LastInGameAt is DateTime lastIn && lastIn >= t.StartedUtc && nowUtc - p.Since >= NotInGameFor)
            {
                _tracked.Remove(t);
                AddIfAllowed(result, nowUtc, new Decision(Act.CloseAndRejoin, t.Pid, t.UserId, t.Name,
                    $"Roblox says it hasn't been in a game for {(int)(nowUtc - p.Since).TotalMinutes} minutes"));
            }
        }
        return result;
    }

    void AddIfAllowed(List<Decision> result, DateTime nowUtc, Decision d)
    {
        var recent = _attempts.TryGetValue(d.UserId, out var list) ? list.Where(a => nowUtc - a < TimeSpan.FromHours(1)).ToList() : new();
        if (list != null) _attempts[d.UserId] = recent;
        bool tooSoon = recent.Count > 0 && nowUtc - recent.Max() < MinGap;
        if (recent.Count < MaxPerHour && !tooSoon)
        {
            result.Add(d);
            return;
        }
        if (!_gaveUpAt.TryGetValue(d.UserId, out DateTime last) || nowUtc - last > TimeSpan.FromHours(1))
        {
            _gaveUpAt[d.UserId] = nowUtc;
            result.Add(d with { Kind = Act.GiveUp, Why = d.Why + $"; already rejoined {recent.Count} times in the last hour" });
        }
    }
}
