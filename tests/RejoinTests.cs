using FluxFlow;

namespace FluxFlow.Tests;

static class RejoinTests
{
    static readonly DateTime T0 = new(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc);

    static string Line(DateTime at, string text) => $"{at:yyyy-MM-ddTHH:mm:ss.fff}Z,1234.5,2b3c,6 {text}";

    public static void Run()
    {
        // ---- reading single lines (strings as Roblox writes them; Bloxstrap uses the same ones)
        T.Check(RobloxLog.Parse(Line(T0, "[FLog::Output] ! Joining game '0f3a62de-1111-2222-3333-444455556666' place 123 at 10.0.0.1")).Kind == LogEventKind.Joining, "joining line");
        T.Check(RobloxLog.Parse(Line(T0, "[FLog::Network] Replicator created: 0x1234")).Kind == LogEventKind.Joined, "joined line");
        T.Check(RobloxLog.Parse(Line(T0, "[FLog::Network] Time to disconnect replication data: 1.080300")).Kind == LogEventKind.Disconnected, "disconnect line");
        T.Check(RobloxLog.Parse(Line(T0, "[FLog::SingleSurfaceApp] leaveUGCGameInternal")).Kind == LogEventKind.Leaving, "you-left line");
        var reason = RobloxLog.Parse(Line(T0, "[FLog::Network] Sending disconnect with reason: 277"));
        T.Check(reason.Kind == LogEventKind.DisconnectReason && reason.Reason == 277, "disconnect reason number");
        var user = RobloxLog.Parse(Line(T0, "[FLog::GameJoinLoadTime] Report game_join_loadtime: placeid:123, universeid:456, userid:789012, other:1"));
        T.Check(user.Kind == LogEventKind.UserInfo && user.UserId == 789012, "user id from the join report");
        T.Check(RobloxLog.Parse(Line(T0, "[FLog::Graphics] something else")).Kind == LogEventKind.None, "other lines are ignored");
        T.Check(RobloxLog.Timestamp(Line(T0.AddSeconds(5), "x")) == T0.AddSeconds(5), "time of a line");

        // ---- following log files in a folder
        string dir = Path.Combine(Path.GetTempPath(), "fluxflow-logs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "0.700.1.7000_20261128T200000Z_Player_ABC12_last.log");
            File.WriteAllLines(file, new[]
            {
                Line(T0, "[FLog::Output] ! Joining game 'x' place 1 at 1.2.3.4"),
                Line(T0.AddSeconds(2), "[FLog::GameJoinLoadTime] Report game_join_loadtime: universeid:5, userid:42"),
                Line(T0.AddSeconds(3), "[FLog::Network] Replicator created: 0x1"),
            });
            File.WriteAllText(Path.Combine(dir, "0.700.1.7000_20261128T200000Z_Studio_1_last.log"), Line(T0, "[FLog::Network] Replicator created: 0x1") + "\n");
            var watcher = new RobloxLogWatcher(dir);
            watcher.Poll(T0.AddSeconds(4));
            LogState? s = watcher.ForUser(42);
            T.Check(s != null && s.InGame && s.JoinedAt == T0.AddSeconds(3), "a player log is read: user 42 in game",
                s == null ? "none" : $"in game {s.InGame} joined {s.JoinedAt}");
            T.Check(watcher.ForUser(0) == null, "Studio logs and logs without a user are not used");

            File.AppendAllLines(file, new[]
            {
                Line(T0.AddMinutes(10), "[FLog::Network] Time to disconnect replication data: 1.0"),
                Line(T0.AddMinutes(10), "[FLog::Network] Sending disconnect with reason: 277"),
            });
            watcher.Poll(T0.AddMinutes(10).AddSeconds(1));
            s = watcher.ForUser(42);
            T.Check(s != null && !s.InGame && s.DisconnectedAt == T0.AddMinutes(10) && s.Reason == 277,
                "new lines are picked up: disconnected with reason 277");

            File.AppendAllLines(file, new[] { Line(T0.AddMinutes(10).AddSeconds(4), "[FLog::Output] ! Joining game 'y' place 2 at 1.2.3.5") });
            watcher.Poll(T0.AddMinutes(10).AddSeconds(5));
            T.Check(watcher.ForUser(42)!.InGame, "a teleport (disconnect, then joining again) counts as in game");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        // ---- decisions
        var alive = new HashSet<int> { 100 };
        LogState? log = null;
        var brain = new RejoinBrain();
        brain.Track(100, 42, "alt1", T0);

        T.Check(brain.Decide(T0.AddMinutes(5), alive, _ => log).Count == 0, "window running, no log: nothing to do");

        log = new LogState { UserId = 42, CreatedUtc = T0.AddSeconds(2), JoinedAt = T0.AddSeconds(20) };
        T.Check(brain.Decide(T0.AddMinutes(6), alive, _ => log).Count == 0, "window in game: nothing to do");

        log.DisconnectedAt = T0.AddMinutes(30);
        log.Reason = 277;
        T.Check(brain.Decide(T0.AddMinutes(30).AddSeconds(10), alive, _ => log).Count == 0,
            "just disconnected: wait a bit (it could be a teleport)");
        var d = brain.Decide(T0.AddMinutes(30).AddSeconds(45), alive, _ => log);
        T.Check(d.Count == 1 && d[0].Kind == RejoinBrain.Act.CloseAndRejoin && d[0].Pid == 100 && d[0].UserId == 42,
            "stuck on the disconnect screen: close and rejoin", string.Join(";", d));

        // a crashed window
        var b2 = new RejoinBrain();
        b2.Track(200, 7, "alt2", T0);
        var crash = b2.Decide(T0.AddMinutes(3), new HashSet<int>(), _ => new LogState { UserId = 7, CreatedUtc = T0, JoinedAt = T0.AddSeconds(30) });
        T.Check(crash.Count == 1 && crash[0].Kind == RejoinBrain.Act.Rejoin, "window gone without leaving: rejoin");
        T.Check(b2.Decide(T0.AddMinutes(4), new HashSet<int>(), _ => null).Count == 0, "it is only rejoined once per crash");

        // left on purpose
        var b3 = new RejoinBrain();
        b3.Track(300, 8, "alt3", T0);
        var left = b3.Decide(T0.AddMinutes(3), new HashSet<int>(),
            _ => new LogState { UserId = 8, CreatedUtc = T0, JoinedAt = T0.AddSeconds(30), LeftAt = T0.AddMinutes(2) });
        T.Check(left.Count == 0, "you pressed Leave in the game: no rejoin");

        // closed from FluxFlow
        var b4 = new RejoinBrain();
        b4.Track(400, 9, "alt4", T0);
        b4.ClosedOnPurpose(400);
        T.Check(b4.Decide(T0.AddMinutes(3), new HashSet<int>(), _ => null).Count == 0, "closed from FluxFlow: no rejoin");

        // a log from an older window of the same account is not used
        var b5 = new RejoinBrain();
        b5.Track(500, 10, "alt5", T0.AddHours(1));
        var old = new LogState { UserId = 10, CreatedUtc = T0, JoinedAt = T0.AddSeconds(30), DisconnectedAt = T0.AddMinutes(20) };
        T.Check(b5.Decide(T0.AddHours(1).AddMinutes(5), new HashSet<int> { 500 }, _ => old).Count == 0,
            "an old log of the same account doesn't count for a new window");

        // switching auto-rejoin on doesn't bring back windows that closed while it was off
        var b7 = new RejoinBrain();
        b7.Track(700, 12, "alt7", T0);
        b7.Track(701, 13, "alt8", T0);
        b7.ForgetGone(new HashSet<int> { 701 });
        T.Check(!b7.IsTracked(700) && b7.IsTracked(701), "turning it on forgets windows that are already gone");

        // not more than 6 rejoins an hour, then one 'giving up' notice
        var b6 = new RejoinBrain();
        int rejoins = 0, giveUps = 0;
        for (int i = 0; i < 10; i++)
        {
            DateTime at = T0.AddMinutes(i * 5);
            b6.Track(600 + i, 11, "alt6", at);
            foreach (var x in b6.Decide(at.AddMinutes(2), new HashSet<int>(), _ => null))
            {
                if (x.Kind == RejoinBrain.Act.Rejoin) { rejoins++; b6.Rejoined(11, at.AddMinutes(2)); }
                if (x.Kind == RejoinBrain.Act.GiveUp) giveUps++;
            }
        }
        T.Check(rejoins == RejoinBrain.MaxPerHour && giveUps == 1, $"at most {RejoinBrain.MaxPerHour} rejoins an hour, then it says so once",
            $"{rejoins} rejoins, {giveUps} give-ups");
    }
}
