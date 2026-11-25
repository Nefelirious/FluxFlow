namespace FluxFlow;

/// <summary>
/// Adds up the XP you gain during a session from a stream of readings of the "EXP current / max" line.
///
/// - A reading is only believed after it was seen twice in a row, so a one-off misread can never add XP.
/// - Level-up: when the maximum goes up, the rest of the old level plus what is already in the new one is added.
///   If you gain several levels between two readings (very rare, readings are about once a second), only one
///   level-up is counted.
/// - If the XP goes down while the maximum stays the same (for example a death penalty), nothing is subtracted:
///   the tracker just follows the new number.
/// - Besides the session average it measures the speed over the last 10 minutes, which follows a change of area
///   quickly, and from that how long the next level will take.
/// Safe to use from two threads: the screen reader feeds it, the window shows it.
/// </summary>
sealed class XpTracker
{
    readonly object _lock = new();

    long _current = -1, _max = -1;            // last believed reading (-1 = none yet)
    long _candidateCurrent = -1, _candidateMax = -1;
    long _gained;
    int _levelUps;
    DateTime? _startedUtc;
    DateTime? _lastGainUtc;
    readonly List<(DateTime At, long Gained)> _history = new();   // total gained after each change, recent ones only

    /// <summary>How far back the "recent" speed looks.</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(10);

    /// <param name="PerHour">Average XP per hour over the whole session.</param>
    /// <param name="RecentPerHour">XP per hour over the last 10 minutes (0 until there is a minute of history).</param>
    /// <param name="ToNextLevel">XP still needed for the next level.</param>
    /// <param name="NextLevelIn">How long the next level takes at the recent speed (null without a recent speed).</param>
    /// <param name="LastGainAt">When XP last went up (null: not since the counter started).</param>
    /// <param name="StartedAt">When the first reading was believed (null: no reading yet).</param>
    public readonly record struct Snapshot(long Gained, int LevelUps, TimeSpan Elapsed, double PerHour, long Current, long Max,
        bool HasReading, double RecentPerHour, long ToNextLevel, TimeSpan? NextLevelIn,
        DateTime? LastGainAt = null, DateTime? StartedAt = null);

    /// <summary>
    /// How long no XP has come in: since the last gain, the first reading, or <paramref name="farmingSinceUtc"/> (when
    /// Auto-attack / Auto-walk was switched on), whichever is latest. Null when the XP line has never been read.
    /// </summary>
    public static TimeSpan? QuietFor(DateTime nowUtc, Snapshot s, DateTime farmingSinceUtc)
    {
        if (!s.HasReading) return null;
        DateTime from = s.LastGainAt ?? s.StartedAt ?? nowUtc;
        if (farmingSinceUtc > from) from = farmingSinceUtc;
        return nowUtc > from ? nowUtc - from : TimeSpan.Zero;
    }

    public void Reset()
    {
        lock (_lock)
        {
            _current = _max = -1;
            _candidateCurrent = _candidateMax = -1;
            _gained = 0;
            _levelUps = 0;
            _startedUtc = null;
            _lastGainUtc = null;
            _history.Clear();
        }
    }

    /// <summary>Feeds one reading. Returns true if the believed numbers changed.</summary>
    public bool Feed(long current, long max, DateTime nowUtc)
    {
        lock (_lock)
        {
            if (current != _candidateCurrent || max != _candidateMax)
            {
                _candidateCurrent = current;   // first sighting: wait for it to be confirmed by the next reading
                _candidateMax = max;
                return false;
            }

            if (_current < 0)
            {
                _current = current;
                _max = max;
                _startedUtc = nowUtc;
                return true;
            }

            if (current == _current && max == _max) return false;

            if (max == _max)
            {
                if (current > _current)
                {
                    _gained += current - _current;
                    _lastGainUtc = nowUtc;
                }
            }
            else if (max > _max)
            {
                _gained += (_max - _current) + current;
                _levelUps++;
                _lastGainUtc = nowUtc;
            }

            _current = current;
            _max = max;
            _history.Add((nowUtc, _gained));
            // keep the last 10 minutes plus the one change just before them
            while (_history.Count > 1 && _history[1].At <= nowUtc - RecentWindow) _history.RemoveAt(0);
            return true;
        }
    }

    public Snapshot Get(DateTime nowUtc)
    {
        lock (_lock)
        {
            TimeSpan elapsed = _startedUtc is DateTime start ? nowUtc - start : TimeSpan.Zero;
            // Per-hour speed needs a little history to mean anything.
            double perHour = elapsed.TotalSeconds >= 30 ? _gained / elapsed.TotalHours : 0;

            double recent = 0;
            TimeSpan span = elapsed < RecentWindow ? elapsed : RecentWindow;
            if (span >= TimeSpan.FromMinutes(1))
            {
                DateTime from = nowUtc - span;
                long before = 0;   // total gained at the start of the window
                foreach (var (at, gained) in _history)
                {
                    if (at > from) break;
                    before = gained;
                }
                recent = (_gained - before) / span.TotalHours;
            }

            long toNext = _current >= 0 ? Math.Max(0, _max - _current) : 0;
            TimeSpan? nextIn = recent > 0 && _current >= 0 ? TimeSpan.FromHours(toNext / recent) : null;
            return new Snapshot(_gained, _levelUps, elapsed, perHour, _current, _max, _current >= 0, recent, toNext, nextIn,
                _lastGainUtc, _startedUtc);
        }
    }
}
