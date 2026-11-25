namespace FluxFlow;

/// <summary>
/// Smart hunting's notebook: which monster types are worth going after.
///
/// A monster type is recognised by its name line above the health bar (how wide it is and whether it is cream or
/// orange; see MobFinder), so no text is read. While Auto-walk goes after a monster it writes down, for that type, how
/// long the fight took once in reach; when XP comes in shortly after, the XP is credited to that type as a kill. It also
/// learns how long walking to a monster takes for each screen pixel it is away.
///
/// What a monster is worth right now = XP per kill / (fight seconds per kill + seconds to walk there). So a strong
/// monster right in front can beat an even better one far away. Thread-safe: the walker writes from its own thread and
/// the window reads it.
/// </summary>
sealed class MobBook
{
    /// <summary>One monster type. Public get/set so it can be saved with the settings.</summary>
    public sealed class Kind
    {
        public float Width { get; set; }
        public bool Warm { get; set; }
        public int Kills { get; set; }
        public long Xp { get; set; }
        public double Seconds { get; set; }        // all time spent going after this type (walking + fighting)
        public double FightSeconds { get; set; }   // only the time with the monster in reach
        public int Samples { get; set; }
    }

    /// <summary>Everything learned, for saving.</summary>
    public sealed class Saved
    {
        public List<Kind> Kinds { get; set; } = new();
        public double WalkSeconds { get; set; }
        public double WalkPx { get; set; }
    }

    public const float Tolerance = 4f;         // names this close in width are the same type (level digits differ a little)
    public const int MinKills = 2;             // a type is known after this many kills...
    public const double GiveUpSeconds = 45;    // ...or after this long without them (then it is worth what it earned, maybe 0)
    public const double CreditWindow = 4;      // XP that arrives this soon after fighting a monster is credited to it
    const double PriorWalkSeconds = 3, PriorWalkPx = 600;   // before anything is measured: 1 second per 200 px

    readonly object _lock = new();
    readonly List<Kind> _kinds = new();
    double _walkSeconds, _walkPx;
    Kind? _last;                               // the type gone after most recently (walking or fighting)
    double _lastAt = double.NegativeInfinity;
    Kind? _fought;                             // the type fought most recently: kills (and so XP) only happen in a fight
    double _foughtAt = double.NegativeInfinity;
    // the approach going on now: from when the monster was first gone after until it was in reach
    double _approachStart, _approachDist;
    bool _approachDone = true;

    public MobBook() { }

    public MobBook(Saved? saved)
    {
        if (saved == null) return;
        foreach (Kind k in saved.Kinds ?? new())
            if (k.Width > 0 && k.Seconds >= 0 && k.FightSeconds >= 0 && k.Xp >= 0 && k.Kills >= 0)
                _kinds.Add(Copy(k));
        if (saved.WalkSeconds >= 0 && saved.WalkPx >= 0)
        {
            _walkSeconds = saved.WalkSeconds;
            _walkPx = saved.WalkPx;
        }
    }

    /// <summary>A copy of every type (for showing).</summary>
    public IReadOnlyList<Kind> Kinds
    {
        get { lock (_lock) return _kinds.Select(Copy).ToList(); }
    }

    public Saved Export()
    {
        lock (_lock) return new Saved { Kinds = _kinds.Select(Copy).ToList(), WalkSeconds = _walkSeconds, WalkPx = _walkPx };
    }

    public void Clear()
    {
        lock (_lock)
        {
            _kinds.Clear();
            _walkSeconds = _walkPx = 0;
            _last = _fought = null;
            _lastAt = _foughtAt = double.NegativeInfinity;
            _approachDone = true;
        }
    }

    /// <summary>Seconds of walking per screen pixel a monster is away (learned).</summary>
    public double WalkPerPx
    {
        get { lock (_lock) return (_walkSeconds + PriorWalkSeconds) / (_walkPx + PriorWalkPx); }
    }

    /// <summary>The type with this name width and colour, or null if not seen yet.</summary>
    public Kind? Find(int width, bool warm)
    {
        lock (_lock)
        {
            Kind? k = FindCore(width, warm);
            return k == null ? null : Copy(k);
        }
    }

    /// <summary>
    /// Auto-walk spent the <paramref name="seconds"/> up to <paramref name="now"/> going after a monster of this type.
    /// <paramref name="distPx"/> is how far it still is on screen (pixels until it is in reach; 0 = in reach, fighting).
    /// </summary>
    public void Engage(int width, bool warm, double now, double seconds, float distPx)
    {
        if (width <= 0 || seconds <= 0) return;
        lock (_lock)
        {
            Kind? k = FindCore(width, warm);
            if (k == null)
            {
                k = new Kind { Width = width, Warm = warm, Samples = 1 };
                _kinds.Add(k);
            }
            else if (k.Samples < 50)
            {
                k.Samples++;
                k.Width += (width - k.Width) / k.Samples;     // running average, settles after a while
            }
            k.Seconds += seconds;
            if (distPx <= 0)
            {
                k.FightSeconds += seconds;
                _fought = k;
                _foughtAt = now;
            }

            // a new approach: another type, or a break since the last step
            double from = now - seconds;
            if (k != _last || from - _lastAt > 1.0)
            {
                _approachStart = from;
                _approachDist = Math.Max(0, distPx);
                _approachDone = false;
            }
            if (!_approachDone && distPx <= 0)
            {
                _approachDone = true;
                if (_approachDist >= 30)                        // a real walk, not a monster that was already close
                {
                    _walkSeconds += from - _approachStart;
                    _walkPx += _approachDist;
                }
            }
            _last = k;
            _lastAt = now;
        }
    }

    /// <summary>
    /// XP came in. True if it was credited to the monster type fought just before (the XP bar is read every half second,
    /// so it can arrive when the walker is already on its way to the next monster).
    /// </summary>
    public bool Credit(long xp, double now)
    {
        if (xp <= 0) return false;
        lock (_lock)
        {
            if (_fought == null || now - _foughtAt > CreditWindow || now < _foughtAt - 1) return false;
            _fought.Xp += xp;
            _fought.Kills++;
            return true;
        }
    }

    /// <summary>
    /// Expected XP per second for going after this monster now (walking there + fighting it). A type that is not known
    /// yet is counted as good as the best known type, so new types get tried. A name that couldn't be measured (width 0,
    /// for example at the edge of the screen) counts as the worst known type until the camera turns to it. Null while
    /// nothing at all is known.
    /// </summary>
    public double? Worth(int width, bool warm, float distPx)
    {
        lock (_lock)
        {
            double walk = (_walkSeconds + PriorWalkSeconds) / (_walkPx + PriorWalkPx) * Math.Max(0, distPx);
            Kind? k = width > 0 ? FindCore(width, warm) : null;
            if (k != null && k.Kills >= MinKills) return PerKill(k).xp / (PerKill(k).fight + walk);
            if (k != null && k.Seconds >= GiveUpSeconds) return k.Xp / k.Seconds;     // hardly ever dies: worth what it gave

            bool unmeasured = width <= 0;
            Kind? best = null;
            double bestRate = 0;
            foreach (Kind other in _kinds)
            {
                if (other.Kills < MinKills) continue;
                var (xp, fight) = PerKill(other);
                double rate = xp / fight;
                if (best == null || (unmeasured ? rate < bestRate : rate > bestRate)) { bestRate = rate; best = other; }
            }
            if (best == null) return null;
            var (bxp, bfight) = PerKill(best);
            return bxp / (bfight + walk);
        }
    }

    /// <summary>Learned XP per kill and fight seconds per kill (null while the type is not known yet).</summary>
    public (double xpPerKill, double secondsPerKill)? Stats(int width, bool warm)
    {
        lock (_lock)
        {
            Kind? k = FindCore(width, warm);
            if (k == null || k.Kills < MinKills) return null;
            var (xp, fight) = PerKill(k);
            return (xp, fight);
        }
    }

    static (double xp, double fight) PerKill(Kind k) =>
        ((double)k.Xp / k.Kills, Math.Max(0.3, k.FightSeconds / k.Kills));

    Kind? FindCore(int width, bool warm)
    {
        Kind? best = null;
        float bestD = Tolerance + 0.001f;
        foreach (Kind k in _kinds)
        {
            if (k.Warm != warm) continue;
            float d = Math.Abs(k.Width - width);
            if (d < bestD) { bestD = d; best = k; }
        }
        return best;
    }

    static Kind Copy(Kind k) => new()
    {
        Width = k.Width, Warm = k.Warm, Kills = k.Kills, Xp = k.Xp, Seconds = k.Seconds, FightSeconds = k.FightSeconds,
        Samples = Math.Max(1, k.Samples)
    };
}
