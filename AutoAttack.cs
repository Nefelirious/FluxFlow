using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// Clicks the left mouse button over and over, for killing monsters while you're away.
///
/// Safety rules, all enforced every single click:
///  - a Roblox window must be the focused window, AND
///  - the mouse pointer must be inside that window.
/// So it can never click on your desktop or in another program, and it stops by itself if you switch away.
///
/// What it does NOT do: it doesn't move the pointer, aim, or walk, and it never touches the Roblox process.
/// It sends ordinary mouse clicks, like an auto-clicker would. F7 (or the switch) turns it off.
/// </summary>
sealed class AutoClicker : IDisposable
{
    const int HoldMilliseconds = 20;        // how long each click is held down
    const int SkillHoldMilliseconds = 30;   // how long a skill key is held down

    /// <summary>How many clicks per second (1-20).</summary>
    public int ClicksPerSecond { get; set; } = 8;

    public bool IsRunning => _thread != null;

    /// <summary>When the last click went out (or when it was switched on). Used by the stuck alert.</summary>
    public DateTime LastActivityUtc => new(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);

    /// <summary>Why it isn't clicking right now ("" while it is clicking). Used by the stuck alert.</summary>
    public string PauseReason => _pauseReason;

    /// <summary>Process id of the Roblox window it last clicked in; 0 if none yet. Used by the stuck alert.</summary>
    public int LastPid => _lastPid;

    /// <summary>
    /// Optional: when set, it clicks only while this returns true (Auto-walk uses it so it clicks only when a monster
    /// is in reach). While it returns false the clicker just waits quietly.
    /// </summary>
    public Func<bool>? Gate { get; set; }

    /// <summary>Progress messages. Raised on a background thread.</summary>
    public event Action<string>? Log;

    /// <summary>
    /// Sets the skills to press between clicks: each one is pressed as soon as its cooldown (in seconds) is over.
    /// It only presses keys, like you would. It can't see whether a skill is really ready or whether you have mana,
    /// so set the cooldown a little longer than the in-game one if a skill sometimes fails. Safe to call while running.
    /// </summary>
    public void SetSkills(IEnumerable<(Keys Key, int CooldownSeconds)> skills)
    {
        var list = new List<Skill>();
        foreach (var (key, seconds) in skills)
        {
            if (key == Keys.None) continue;

            ushort virtualKey = (ushort)key;
            uint mapped = MapVirtualKeyW(virtualKey, MapVkToVscEx);
            uint prefix = mapped & 0xFF00;

            list.Add(new Skill
            {
                Vk = virtualKey,
                Scan = (ushort)(mapped & 0xFF),
                Extended = prefix == 0xE000 || prefix == 0xE100,   // arrows, Insert/Delete, Home/End...
                CooldownMs = Math.Max(1, seconds) * 1000L
            });
        }

        _skills = list.ToArray();
    }

    sealed class Skill
    {
        public ushort Vk;
        public ushort Scan;
        public bool Extended;
        public long CooldownMs;
        public long NextDueMs;   // 0 = ready right away
    }

    volatile Skill[] _skills = Array.Empty<Skill>();

    Thread? _thread;
    CancellationTokenSource? _cts;
    long _lastActivityTicks = DateTime.UtcNow.Ticks;
    volatile string _pauseReason = "";
    volatile int _lastPid;
    int _clicks;

    public void Start()
    {
        if (_thread != null) return;

        _clicks = 0;
        _lastPid = 0;
        _pauseReason = "";
        Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _thread = new Thread(() => Loop(token)) { IsBackground = true, Name = "FluxFlow auto-attack" };
        _thread.Start();
    }

    public void Stop()
    {
        if (_thread == null) return;

        _cts?.Cancel();
        _thread.Join(1500);
        _thread = null;
        _cts?.Dispose();
        _cts = null;
        _pauseReason = "";
        Log?.Invoke($"Auto-attack stopped ({_clicks} clicks).");
    }

    public void Dispose() => Stop();

    void Loop(CancellationToken ct)
    {
        // Same physical-pixel coordinates as Auto-fish, so the window rectangle and the pointer position agree.
        SetThreadDpiAwarenessContext(new IntPtr(-4));   // PER_MONITOR_AWARE_V2
        timeBeginPeriod(1);

        var clock = Stopwatch.StartNew();
        HashSet<int> robloxPids = new();
        long nextPidRefresh = 0;
        string lastReason = "?";   // "?" so the very first state gets reported

        try
        {
            while (!ct.IsCancellationRequested)
            {
                long now = clock.ElapsedMilliseconds;
                if (now >= nextPidRefresh)
                {
                    robloxPids = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
                    nextPidRefresh = now + 2000;
                }

                IntPtr hwnd = GetForegroundWindow();
                string reason = "";

                if (!AutoFisher.TryGetClientArea(hwnd, robloxPids, out Rectangle client))
                    reason = "no Roblox window is focused";
                else
                {
                    GetWindowThreadProcessId(hwnd, out uint windowPid);
                    _lastPid = (int)windowPid;

                    if (!GetCursorPos(out POINT pointer) || !client.Contains(pointer.X, pointer.Y))
                        reason = "the mouse pointer is outside the Roblox window";
                }

                _pauseReason = reason;

                if (reason != lastReason)
                {
                    lastReason = reason;
                    Log?.Invoke(reason.Length == 0
                        ? "Auto-attack is clicking. F7 turns it off."
                        : $"Auto-attack is waiting: {reason}.");
                }

                if (reason.Length > 0)
                {
                    Thread.Sleep(200);
                    continue;
                }

                // Waiting for the walker to say a monster is in reach: no click, no message, check again very soon.
                Func<bool>? gate = Gate;
                if (gate != null && !gate())
                {
                    Thread.Sleep(25);
                    continue;
                }

                // Check the window once more right before the click: the person may have just switched away.
                if (GetForegroundWindow() == hwnd)
                {
                    PressDueSkill(clock.ElapsedMilliseconds);
                    Click();
                }

                int period = 1000 / Math.Clamp(ClicksPerSecond, 1, 20);
                Thread.Sleep(Math.Max(5, period - HoldMilliseconds));
            }
        }
        finally
        {
            timeEndPeriod(1);
        }
    }

    /// <summary>Presses the first skill whose cooldown is over. Only one per round, so the clicks keep flowing.</summary>
    void PressDueSkill(long nowMs)
    {
        foreach (Skill skill in _skills)
        {
            if (nowMs < skill.NextDueMs) continue;

            skill.NextDueMs = nowMs + skill.CooldownMs;

            SendKey(skill, keyUp: false);
            try
            {
                Thread.Sleep(SkillHoldMilliseconds);
            }
            finally
            {
                SendKey(skill, keyUp: true);   // always let go, even if we're being stopped
            }
            return;
        }
    }

    void Click()
    {
        SendMouse(MouseLeftDown);
        try
        {
            Thread.Sleep(HoldMilliseconds);
        }
        finally
        {
            SendMouse(MouseLeftUp);   // always let go, even if we're being stopped
        }

        _clicks++;
        Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

        if (_clicks % 250 == 0)
            Log?.Invoke($"Auto-attack: {_clicks} clicks so far. F7 turns it off.");
    }

    // ------------------------------------------------------------------ sending clicks and key presses

    const uint InputMouse = 0;
    const uint InputKeyboard = 1;
    const uint MouseMove = 0x0001;       // relative move (dx, dy in mouse steps)
    const uint MouseLeftDown = 0x0002;
    const uint MouseLeftUp = 0x0004;
    const uint KeyEventExtended = 0x0001;
    const uint KeyEventKeyUp = 0x0002;
    const uint KeyEventScanCode = 0x0008;
    const uint MapVkToVscEx = 4;   // virtual key -> hardware scan code (with a 0xE0 prefix for extended keys)

    /// <summary>
    /// Moves the mouse sideways by <paramref name="dx"/> steps (+ = right), as a real mouse would. With Shift-Lock this turns
    /// the camera. Sent in small pieces of the same size every time, so a big move turns the camera as much as the same
    /// steps sent bit by bit (Windows' pointer speed-up would otherwise make big moves count for more).
    /// </summary>
    internal static void MoveMouseBy(int dx)
    {
        const int Piece = 10;
        int left = Math.Abs(dx), sign = Math.Sign(dx);
        var inputs = new List<INPUT>();
        while (left > 0)
        {
            int step = Math.Min(Piece, left);
            inputs.Add(new INPUT { type = InputMouse, U = new InputUnion { mi = new MOUSEINPUT { dx = sign * step, dwFlags = MouseMove } } });
            left -= step;
        }
        if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    static void SendMouse(uint flags) =>
        SendOne(new INPUT { type = InputMouse, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags } } });

    static void SendKey(Skill skill, bool keyUp)
    {
        // Prefer the hardware scan code (what a real keyboard sends); fall back to the virtual key if there is none.
        KEYBDINPUT key = skill.Scan != 0
            ? new KEYBDINPUT
            {
                wScan = skill.Scan,
                dwFlags = KeyEventScanCode | (keyUp ? KeyEventKeyUp : 0) | (skill.Extended ? KeyEventExtended : 0)
            }
            : new KEYBDINPUT { wVk = skill.Vk, dwFlags = keyUp ? KeyEventKeyUp : 0 };

        SendOne(new INPUT { type = InputKeyboard, U = new InputUnion { ki = key } });
    }

    static void SendOne(INPUT input) => SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    // The union holds the largest member (MOUSEINPUT) so the struct has the size Windows expects (40 bytes on 64-bit).
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
}
