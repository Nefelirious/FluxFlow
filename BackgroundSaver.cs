using System.Runtime.InteropServices;

namespace FluxFlow;

enum SaverLevel
{
    Light = 0,    // lower CPU priority for background windows
    Strong = 1    // also Windows "efficiency mode" and low memory priority
}

/// <summary>
/// Many Roblox windows compete for the same CPU. This keeps the window you're using at normal priority and
/// slows the others down, so your PC stays responsive. It is the same thing Task Manager's "Set priority" and
/// "Efficiency mode" do, using ordinary Windows calls: nothing is injected into Roblox and no handle to a Roblox
/// process is kept (each change opens one, applies the setting and closes it again).
///
/// Honest expectations: priorities decide who gets the CPU when there is not enough for everyone. They do not
/// shrink how much memory each window uses. "Strong" lets Windows take memory back from background windows
/// first when RAM runs short.
/// </summary>
sealed class BackgroundSaver
{
    const uint ProcessSetInformation = 0x0200;
    const uint ProcessQueryLimitedInformation = 0x1000;
    const uint BelowNormalPriorityClass = 0x00004000;
    const uint NormalPriorityClass = 0x00000020;

    const int ProcessMemoryPriorityClass = 0;
    const int ProcessPowerThrottlingClass = 4;
    const uint MemoryPriorityVeryLow = 1;
    const uint MemoryPriorityNormal = 5;

    // pid -> what is currently applied: -1 = normal, otherwise (int)SaverLevel
    readonly Dictionary<int, int> _applied = new();
    readonly HashSet<int> _failed = new();   // windows Windows refused to change; not retried
    string _lastSummary = "";

    public SaverLevel Level { get; set; } = SaverLevel.Light;
    public bool IsRunning { get; private set; }

    /// <summary>Short status messages. Raised on whatever thread calls Tick (the UI thread).</summary>
    public event Action<string>? Log;

    public void Start()
    {
        IsRunning = true;
        _lastSummary = "";
        Tick();
    }

    /// <summary>Turns the saver off and puts every window back to normal.</summary>
    public void Stop()
    {
        IsRunning = false;

        foreach (var (pid, state) in _applied.ToList())
        {
            if (state != -1) Apply(pid, null);
        }

        _applied.Clear();
        _failed.Clear();
        _lastSummary = "";
    }

    /// <summary>Call every couple of seconds while running: follows which window has focus.</summary>
    public void Tick()
    {
        if (!IsRunning) return;

        int focusedPid = GetFocusedProcessId();
        var pids = RobloxApi.GetInstances().Select(i => i.Pid).ToList();

        foreach (int gone in _applied.Keys.Where(k => !pids.Contains(k)).ToList()) _applied.Remove(gone);
        _failed.RemoveWhere(p => !pids.Contains(p));

        int slowed = 0;
        int inFocus = 0;

        foreach (int pid in pids)
        {
            bool focused = pid == focusedPid;
            if (focused) inFocus++;

            if (_failed.Contains(pid)) continue;

            int wanted = focused ? -1 : (int)Level;

            if (!_applied.TryGetValue(pid, out int current) || current != wanted)
            {
                // A window we've never touched and that is already in focus needs nothing.
                if (!(wanted == -1 && !_applied.ContainsKey(pid)))
                {
                    if (!Apply(pid, focused ? null : Level))
                    {
                        _failed.Add(pid);
                        continue;
                    }
                }
                _applied[pid] = wanted;
            }

            if (wanted != -1) slowed++;
        }

        string summary = $"Background saver ({Level}): {slowed} background window(s) slowed, {inFocus} in focus";
        if (_failed.Count > 0) summary += $", {_failed.Count} couldn't be changed (Windows refused access)";
        summary += ".";

        if (summary != _lastSummary)
        {
            _lastSummary = summary;
            Log?.Invoke(summary);
        }
    }

    /// <summary>Applies (level) or removes (null) the slow-down for one process. False if Windows refuses.</summary>
    bool Apply(int pid, SaverLevel? level)
    {
        IntPtr handle = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            WriteLog($"PID {pid}: couldn't open the process (error {Marshal.GetLastWin32Error()})");
            return false;
        }

        try
        {
            bool slow = level != null;
            if (!SetPriorityClass(handle, slow ? BelowNormalPriorityClass : NormalPriorityClass))
            {
                WriteLog($"PID {pid}: couldn't change the priority (error {Marshal.GetLastWin32Error()})");
                return false;
            }

            // The two extras are best effort: older Windows versions simply don't have them.
            bool strong = level == SaverLevel.Strong;

            var power = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = 1,
                ControlMask = 1,                 // we are taking control of "execution speed" throttling
                StateMask = strong ? 1u : 0u     // 1 = throttle (efficiency mode), 0 = explicitly don't
            };
            SetProcessInformationPower(handle, ProcessPowerThrottlingClass, ref power,
                Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());

            var memory = new MEMORY_PRIORITY_INFORMATION
            {
                MemoryPriority = strong ? MemoryPriorityVeryLow : MemoryPriorityNormal
            };
            SetProcessInformationMemory(handle, ProcessMemoryPriorityClass, ref memory,
                Marshal.SizeOf<MEMORY_PRIORITY_INFORMATION>());

            return true;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    static int GetFocusedProcessId()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return -1;

        GetWindowThreadProcessId(hwnd, out uint pid);
        return (int)pid;
    }

    // ------------------------------------------------------------------ logging

    static readonly string LogPath = Path.Combine(AppPaths.DataDir, "saver.log");

    static void WriteLog(string line)
    {
        try
        {
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > 100_000) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break the feature.
        }
    }

    // ------------------------------------------------------------------ Windows API

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORY_PRIORITY_INFORMATION
    {
        public uint MemoryPriority;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

    [DllImport("kernel32.dll", EntryPoint = "SetProcessInformation", SetLastError = true)]
    static extern bool SetProcessInformationPower(IntPtr process, int informationClass,
        ref PROCESS_POWER_THROTTLING_STATE information, int size);

    [DllImport("kernel32.dll", EntryPoint = "SetProcessInformation", SetLastError = true)]
    static extern bool SetProcessInformationMemory(IntPtr process, int informationClass,
        ref MEMORY_PRIORITY_INFORMATION information, int size);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
