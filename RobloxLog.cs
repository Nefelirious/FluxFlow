using System.Globalization;
using System.Text.RegularExpressions;

namespace FluxFlow;

/// <summary>What one line of a Roblox log file says (only the lines auto-rejoin cares about).</summary>
enum LogEventKind { None, Joining, Joined, Disconnected, DisconnectReason, Leaving, UserInfo }

readonly record struct LogEvent(LogEventKind Kind, long UserId = 0, int Reason = 0);

/// <summary>
/// Reads Roblox's own log files (%LOCALAPPDATA%\Roblox\logs). Every Roblox window writes one, and it says when the game
/// was joined, when the connection to the game server ended and why, and when you left on purpose. The text markers
/// are the same ones the open-source Roblox launcher Bloxstrap uses. Roblox may change its log text in an update; then
/// auto-rejoin only still notices windows that close.
/// </summary>
static class RobloxLog
{
    const string Joining = "[FLog::Output] ! Joining game";
    const string Joined = "[FLog::Network] Replicator created:";
    const string Disconnected = "[FLog::Network] Time to disconnect replication data:";
    const string Reason = "[FLog::Network] Sending disconnect with reason:";
    const string Leaving = "[FLog::SingleSurfaceApp] leaveUGCGameInternal";
    const string JoinReport = "[FLog::GameJoinLoadTime] Report game_join_loadtime:";

    static readonly Regex UserIdPattern = new(@"userid:([0-9]+)", RegexOptions.Compiled);
    static readonly Regex ReasonPattern = new(@"reason:\s*([0-9]+)", RegexOptions.Compiled);

    public static LogEvent Parse(string line)
    {
        if (line.Contains(Disconnected, StringComparison.Ordinal)) return new LogEvent(LogEventKind.Disconnected);
        if (line.Contains(Joined, StringComparison.Ordinal)) return new LogEvent(LogEventKind.Joined);
        if (line.Contains(Joining, StringComparison.Ordinal)) return new LogEvent(LogEventKind.Joining);
        if (line.Contains(Leaving, StringComparison.Ordinal)) return new LogEvent(LogEventKind.Leaving);
        if (line.Contains(Reason, StringComparison.Ordinal))
        {
            Match m = ReasonPattern.Match(line);
            return new LogEvent(LogEventKind.DisconnectReason, Reason: m.Success && int.TryParse(m.Groups[1].Value, out int r) ? r : 0);
        }
        if (line.Contains(JoinReport, StringComparison.Ordinal))
        {
            Match m = UserIdPattern.Match(line);
            if (m.Success && long.TryParse(m.Groups[1].Value, out long id)) return new LogEvent(LogEventKind.UserInfo, UserId: id);
        }
        return default;
    }

    /// <summary>The time at the start of a log line ("2026-11-28T20:00:05.123Z,..."), in UTC.</summary>
    public static DateTime? Timestamp(string line)
    {
        int comma = line.IndexOf(',');
        if (comma < 19) return null;
        return DateTime.TryParse(line.AsSpan(0, comma), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime t) ? t : null;
    }
}

/// <summary>What one Roblox log file has said so far.</summary>
sealed class LogState
{
    public string File { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public long UserId { get; set; }
    public DateTime? JoinedAt { get; set; }        // last time a game was joined (also after a teleport)
    public DateTime? DisconnectedAt { get; set; }  // last time the connection to a game server ended
    public DateTime? LeftAt { get; set; }          // last time you left the game on purpose
    public int Reason { get; set; }                // the last disconnect reason number (0 = unknown)
    public long ReadUpTo { get; set; }             // how much of the file has been read

    /// <summary>In a game: joined, and not disconnected since.</summary>
    public bool InGame => JoinedAt != null && (DisconnectedAt == null || JoinedAt >= DisconnectedAt);
}

/// <summary>Follows the Roblox player log files: reads only the new part of each recent file every time it is asked.</summary>
sealed class RobloxLogWatcher
{
    readonly string _dir;
    readonly Dictionary<string, LogState> _files = new(StringComparer.OrdinalIgnoreCase);

    public RobloxLogWatcher(string dir) => _dir = dir;

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    /// <summary>Reads what is new in the player logs written in the last 6 hours. nowUtc is used for lines without a time.</summary>
    public void Poll(DateTime nowUtc)
    {
        if (!Directory.Exists(_dir)) return;
        foreach (var info in new DirectoryInfo(_dir).EnumerateFiles("*.log"))
        {
            if (!info.Name.Contains("Player", StringComparison.OrdinalIgnoreCase)) continue;   // not Studio or the launcher
            if (info.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-6) && !_files.ContainsKey(info.FullName)) continue;   // file age: real clock
            if (!_files.TryGetValue(info.FullName, out LogState? state))
            {
                state = new LogState { File = info.FullName, CreatedUtc = info.CreationTimeUtc };
                _files[info.FullName] = state;
            }
            if (info.Length > state.ReadUpTo) ReadNew(state, nowUtc);
        }
    }

    static void ReadNew(LogState state, DateTime nowUtc)
    {
        try
        {
            // Roblox keeps writing the file, so open it in a way that lets it go on writing.
            using var stream = new FileStream(state.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= state.ReadUpTo) return;
            stream.Seek(state.ReadUpTo, SeekOrigin.Begin);
            int count = (int)Math.Min(stream.Length - state.ReadUpTo, 8 * 1024 * 1024);
            byte[] bytes = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = stream.Read(bytes, got, count - got);
                if (n <= 0) break;
                got += n;
            }

            // Only whole lines: a line Roblox is still writing is read next time.
            int lastNewline = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, got - 1));
            if (lastNewline < 0) return;
            string text = System.Text.Encoding.UTF8.GetString(bytes, 0, lastNewline + 1);
            state.ReadUpTo += lastNewline + 1;

            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                LogEvent e = RobloxLog.Parse(line);
                if (e.Kind == LogEventKind.None) continue;
                DateTime at = RobloxLog.Timestamp(line) ?? nowUtc;
                switch (e.Kind)
                {
                    case LogEventKind.Joining:
                    case LogEventKind.Joined: state.JoinedAt = at; break;
                    case LogEventKind.Disconnected: state.DisconnectedAt = at; break;
                    case LogEventKind.DisconnectReason: state.Reason = e.Reason; break;
                    case LogEventKind.Leaving: state.LeftAt = at; break;
                    case LogEventKind.UserInfo: state.UserId = e.UserId; break;
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The newest player log that belongs to this Roblox user (null if none).</summary>
    public LogState? ForUser(long userId) =>
        userId == 0 ? null : _files.Values.Where(s => s.UserId == userId).OrderByDescending(s => s.CreatedUtc).FirstOrDefault();
}
