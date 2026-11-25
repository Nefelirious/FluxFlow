using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FluxFlow;

enum AfkAction
{
    Jump = 0,
    StepForwardBack = 1,
    CustomKey = 2
}

enum PressResult
{
    Pressed,
    NoWindow,
    NoFocus
}

/// <summary>
/// Stops Roblox from disconnecting a window for being idle (it does that after ~20 minutes without input).
///
/// How: every few minutes each Roblox window is briefly brought to the front, a key is tapped with
/// ordinary Windows keyboard input (the same thing AutoHotkey or a macro keyboard does), and the window
/// you were using is restored. Nothing is injected into Roblox and its process is never touched.
///
/// Good manners built in:
///  - it waits while YOU are using the PC (no stolen focus mid-sentence)...
///  - ...unless a window is getting close to the idle limit, in which case it goes ahead anyway
///  - a window that refuses focus is retried a minute later, not every few seconds
/// The PC has to be awake and unlocked: Windows ignores simulated keys on a locked screen.
/// </summary>
sealed class AntiAfk
{
    // Hardware scan codes (games usually read these rather than virtual-key codes).
    const ushort ScanSpace = 0x39;
    const ushort ScanW = 0x11;
    const ushort ScanS = 0x1F;
    const ushort VkF13 = 0x7C;      // a key nothing uses; tapping it lets us take focus legitimately

    const int SW_MINIMIZE = 6;
    const int SW_RESTORE = 9;

    static readonly TimeSpan MustPressBy = TimeSpan.FromMinutes(15);   // never let a window go longer than this
    static readonly TimeSpan UserQuietFor = TimeSpan.FromSeconds(10);  // "you're busy" threshold
    static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);
    static readonly TimeSpan BatchSlack = TimeSpan.FromSeconds(90);    // windows this close to being due join the same round

    readonly Dictionary<int, DateTime> _lastPress = new();   // Roblox PID -> last time we pressed a key (UTC)
    readonly Dictionary<int, DateTime> _nextTry = new();     // Roblox PID -> don't retry before this (UTC)
    bool _busy;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);
    public AfkAction Action { get; set; } = AfkAction.Jump;

    /// <summary>The key that is pressed when Action is CustomKey. Any single keyboard key.</summary>
    public Keys CustomKey { get; set; } = Keys.Space;

    /// <summary>Human-readable result of each round.</summary>
    public event Action<string>? Log;

    /// <summary>Call when Anti-AFK is switched on: windows that are already open are treated as due now.</summary>
    public void MarkAllDue()
    {
        foreach (var (pid, _) in RobloxApi.GetInstances())
            _lastPress[pid] = DateTime.UtcNow - Interval;
    }

    /// <summary>Call every few seconds. Visits any Roblox window that is due. force = "test now".</summary>
    public async Task TickAsync(bool force = false)
    {
        if (_busy) return;
        _busy = true;

        try
        {
            var pids = RobloxApi.GetInstances().Select(i => i.Pid).ToList();

            foreach (int gone in _lastPress.Keys.Where(k => !pids.Contains(k)).ToList())
            {
                _lastPress.Remove(gone);
                _nextTry.Remove(gone);
            }

            if (pids.Count == 0)
            {
                if (force) Log?.Invoke("Anti-AFK: no Roblox windows are running.");
                return;
            }

            var now = DateTime.UtcNow;
            var due = new List<int>();

            foreach (int pid in pids)
            {
                if (!_lastPress.TryGetValue(pid, out var last))
                {
                    _lastPress[pid] = now;          // brand-new window: its idle clock starts now
                    last = now;
                }

                if (force) { due.Add(pid); continue; }
                if (_nextTry.TryGetValue(pid, out var retryAt) && now < retryAt) continue;
                // Windows that are nearly due join this round too: one interruption instead of several,
                // and windows launched a little apart don't end up on separate schedules.
                TimeSpan slack = TimeSpan.FromTicks(Math.Min(BatchSlack.Ticks, Interval.Ticks / 2));
                if (now - last >= Interval - slack) due.Add(pid);
            }

            if (due.Count == 0) return;

            // Don't grab focus while the person is typing, unless a window is nearly out of time.
            bool urgent = force || due.Any(pid => now - _lastPress[pid] >= MustPressBy);
            if (!urgent && UserIdleTime() < UserQuietFor) return;   // check again in a few seconds

            IntPtr previous = GetForegroundWindow();
            int ok = 0;
            var failures = new Dictionary<int, PressResult>();
            var pending = due;

            // Up to two passes: a window that refuses focus the first time often accepts it a moment later.
            for (int pass = 1; pass <= 2 && pending.Count > 0; pass++)
            {
                var stillFailing = new List<int>();

                foreach (int pid in pending)
                {
                    PressResult result = await PressInAsync(pid);
                    WriteLog($"pass {pass}: PID {pid} -> {result}");

                    if (result == PressResult.Pressed)
                    {
                        ok++;
                        failures.Remove(pid);
                        _nextTry.Remove(pid);
                    }
                    else
                    {
                        failures[pid] = result;
                        stillFailing.Add(pid);
                    }
                }

                pending = stillFailing;
                if (pending.Count > 0 && pass == 1) await Task.Delay(1500);
            }

            foreach (int pid in pending) _nextTry[pid] = DateTime.UtcNow + RetryAfterFailure;
            int noWindow = failures.Values.Count(r => r == PressResult.NoWindow);
            int noFocus = failures.Values.Count(r => r == PressResult.NoFocus);

            // Give the person their window back.
            if (previous != IntPtr.Zero && IsWindow(previous) && GetForegroundWindow() != previous)
                SetForegroundWindow(previous);

            string what = Action switch
            {
                AfkAction.Jump => "a jump",
                AfkAction.StepForwardBack => "a step forward and back",
                _ => $"a press of {CustomKey}"
            };
            string message = $"Anti-AFK {DateTime.Now:HH:mm}: {what} sent to {ok} of {pids.Count} Roblox window(s).";
            if (due.Count < pids.Count) message += $" {pids.Count - due.Count} weren't due yet.";
            if (noWindow > 0) message += $" {noWindow} had no window I could find.";
            if (noFocus > 0) message += $" Windows wouldn't let me focus {noFocus}; retrying shortly.";
            WriteLog(message);
            Log?.Invoke(message);
        }
        finally
        {
            _busy = false;
        }
    }

    // ------------------------------------------------------------------ one window

    async Task<PressResult> PressInAsync(int pid)
    {
        IntPtr hwnd = GetMainWindow(pid);
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return PressResult.NoWindow;

        bool wasMinimized = IsIconic(hwnd);
        WriteLog($"PID {pid}: window 0x{hwnd.ToInt64():X}, minimized={wasMinimized}");
        if (wasMinimized)
        {
            ShowWindow(hwnd, SW_RESTORE);
            await Task.Delay(500);
        }

        bool focused = await FocusAsync(hwnd);
        if (focused)
        {
            await Task.Delay(400);   // let the game notice it has focus

            switch (Action)
            {
                case AfkAction.Jump:
                    await TapAsync(ScanSpace, 120);
                    break;

                case AfkAction.StepForwardBack:
                    await TapAsync(ScanW, 250);
                    await TapAsync(ScanS, 250);
                    break;

                case AfkAction.CustomKey:
                    await TapKeyAsync(CustomKey, 120);
                    break;
            }

            _lastPress[pid] = DateTime.UtcNow;
        }

        if (wasMinimized) ShowWindow(hwnd, SW_MINIMIZE);
        return focused ? PressResult.Pressed : PressResult.NoFocus;
    }

    /// <summary>Brings a window to the front. Windows is picky about this, so there are fallbacks.</summary>
    static async Task<bool> FocusAsync(IntPtr hwnd)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (GetForegroundWindow() == hwnd) return true;

            SetForegroundWindow(hwnd);
            await Task.Delay(150);
            if (GetForegroundWindow() == hwnd) return true;

            if (attempt == 0)
            {
                // A process that has just produced keyboard input is allowed to take focus.
                SendVirtualKey(VkF13, keyUp: false);
                SendVirtualKey(VkF13, keyUp: true);
                await Task.Delay(100);
            }
            else if (attempt == 1)
            {
                // Briefly share input state with the current foreground window.
                uint foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
                uint thisThread = GetCurrentThreadId();
                if (foregroundThread != 0 && foregroundThread != thisThread)
                {
                    AttachThreadInput(thisThread, foregroundThread, true);
                    SetForegroundWindow(hwnd);
                    AttachThreadInput(thisThread, foregroundThread, false);
                    await Task.Delay(150);
                }
            }
            else
            {
                // Last resort: the (older, but still working) call Alt+Tab itself uses.
                SwitchToThisWindow(hwnd, true);
                await Task.Delay(250);
            }
        }

        return GetForegroundWindow() == hwnd;
    }

    static readonly string LogPath = Path.Combine(AppPaths.DataDir, "antiafk.log");

    /// <summary>Appends a line to %LOCALAPPDATA%\FluxFlow\antiafk.log (kept small) to help troubleshooting.</summary>
    static void WriteLog(string line)
    {
        try
        {
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > 200_000) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break the feature.
        }
    }

    internal static IntPtr GetMainWindow(int pid)
    {
        try
        {
            // Short-lived handle on purpose: we never keep a handle to a Roblox process.
            using var p = Process.GetProcessById(pid);
            return p.MainWindowHandle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    // ------------------------------------------------------------------ keyboard input

    static async Task TapAsync(ushort scanCode, int holdMilliseconds)
    {
        SendScanCode(scanCode, keyUp: false);
        await Task.Delay(holdMilliseconds);
        SendScanCode(scanCode, keyUp: true);
        await Task.Delay(150);
    }

    /// <summary>Taps any keyboard key (a System.Windows.Forms.Keys value), preferring its hardware scan code.</summary>
    static async Task TapKeyAsync(Keys key, int holdMilliseconds)
    {
        ushort virtualKey = (ushort)key;
        uint mapped = MapVirtualKeyW(virtualKey, MapVkToVscEx);
        ushort scanCode = (ushort)(mapped & 0xFF);
        uint prefix = mapped & 0xFF00;
        bool extended = prefix == 0xE000 || prefix == 0xE100;   // arrows, Insert/Delete, Home/End, etc.

        if (scanCode == 0)
        {
            // No scan code exists for this key: fall back to the virtual-key code.
            SendVirtualKey(virtualKey, keyUp: false);
            await Task.Delay(holdMilliseconds);
            SendVirtualKey(virtualKey, keyUp: true);
            await Task.Delay(150);
            return;
        }

        SendScanCode(scanCode, keyUp: false, extended);
        await Task.Delay(holdMilliseconds);
        SendScanCode(scanCode, keyUp: true, extended);
        await Task.Delay(150);
    }

    const uint InputKeyboard = 1;
    const uint KeyEventExtended = 0x0001;
    const uint KeyEventKeyUp = 0x0002;
    const uint MapVkToVscEx = 4;   // MAPVK_VK_TO_VSC_EX: virtual key -> scan code (with 0xE0 prefix for extended keys)
    const uint KeyEventScanCode = 0x0008;

    internal static void SendScanCode(ushort scanCode, bool keyUp, bool extended = false) =>
        Send(new KEYBDINPUT
        {
            wVk = 0,
            wScan = scanCode,
            dwFlags = KeyEventScanCode | (keyUp ? KeyEventKeyUp : 0) | (extended ? KeyEventExtended : 0)
        });

    static void SendVirtualKey(ushort virtualKey, bool keyUp) =>
        Send(new KEYBDINPUT { wVk = virtualKey, wScan = 0, dwFlags = keyUp ? KeyEventKeyUp : 0 });

    static void Send(KEYBDINPUT key)
    {
        var input = new INPUT { type = InputKeyboard, U = new InputUnion { ki = key } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    /// <summary>How long since the person last touched the keyboard or mouse.</summary>
    static TimeSpan UserIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.MaxValue;

        uint idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    // ------------------------------------------------------------------ Windows API

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    // The union must contain the largest member (MOUSEINPUT) so the struct has the size Windows expects.
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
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
    struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr hWnd, [MarshalAs(UnmanagedType.Bool)] bool fAltTab);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
