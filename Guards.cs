namespace FluxFlow;

/// <summary>
/// Lets several Roblox windows run at once.
///
/// Per current research (Oct 2026), the Roblox client creates a named EVENT called
/// "ROBLOX_singletonEvent" and signals it to make an older client quit. A MUTEX with the
/// exact same name (case-sensitive, no prefix), created BEFORE the first client starts,
/// makes that fail, so older windows stay open.
///
/// We deliberately do NOT touch "ROBLOX_singletonMutex": clients wait on it while handing over,
/// and holding it can stall launches. (The old trick of holding that one no longer works.)
/// </summary>
sealed class SingletonGuard : IDisposable
{
    const string Name = "ROBLOX_singletonEvent";

    Mutex? _mutex;

    public bool IsHolding => _mutex != null;
    public string? LastError { get; private set; }

    public bool Acquire()
    {
        if (_mutex != null) return true;
        LastError = null;

        try
        {
            // initiallyOwned: false -> we only keep the name alive, we never "own" it.
            // If something else already created a mutex with this name (another multi-window
            // tool), we simply share it: the goal is met either way.
            _mutex = new Mutex(false, Name, out _);
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The name already exists as a different kind of object: a Roblox process is running
            // and has created its event. Our guard has to exist before the first client starts.
            LastError = "Roblox is already running, so the guard can't be set up. " +
                        "Close ALL Roblox windows (and Roblox in the system tray), then try again.";
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public void Release()
    {
        _mutex?.Dispose();
        _mutex = null;
    }

    public void Dispose() => Release();
}

/// <summary>
/// EXPERIMENTAL. All Roblox clients share two login/state files. When several clients run, that
/// can cause teleport error 773 or wrong-account state. Opening the files exclusively
/// (share mode "none") while our clients run is one reported workaround. Off by default.
/// </summary>
sealed class LoginFileLock : IDisposable
{
    static readonly string[] Files = { "RobloxCookies.dat", "appStorage.json" };
    readonly List<FileStream> _held = new();

    public bool IsHolding => _held.Count > 0;

    /// <summary>Returns how many files were locked.</summary>
    public int Acquire()
    {
        Release();

        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox", "LocalStorage");

        foreach (string name in Files)
        {
            string path = Path.Combine(dir, name);
            try
            {
                if (File.Exists(path))
                    _held.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None));
            }
            catch (IOException) { /* already open in a running Roblox client */ }
            catch (UnauthorizedAccessException) { }
        }

        return _held.Count;
    }

    public void Release()
    {
        foreach (var s in _held) s.Dispose();
        _held.Clear();
    }

    public void Dispose() => Release();
}
