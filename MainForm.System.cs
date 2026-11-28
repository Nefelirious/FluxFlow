using System.Diagnostics;
using Microsoft.Win32;

namespace FluxFlow;

/// <summary>
/// Multiple Roblox windows, protecting the shared login, keeping the PC awake, the tray icon's text, updates, the files
/// and debug pictures, and the theme (the page's colours and the title bar).
/// </summary>
partial class MainForm
{
    static readonly Color DarkBackground = Color.FromArgb(0x0B, 0x0C, 0x10);    // the page's dark background
    static readonly Color LightBackground = Color.FromArgb(0xF4, 0xF5, 0xF9);   // the page's light background
    static readonly float DisplayScale = DetectScale();

    UpdateInfo? _update;
    bool _updateChecking, _installing, _snapshotCountdown;

    // =================================================================== multiple windows, shared login

    void ApplyMultiInstance(bool on)
    {
        if (on)
        {
            if (_singleton.Acquire())
            {
                Say("multi", "Multiple Roblox windows are allowed. Launch as many accounts as you like.");
                return;
            }

            string message = _singleton.LastError ?? "Couldn't enable multiple windows.";
            Say("multi", message, "warn");
            Warn(message);
        }
        else
        {
            _singleton.Release();
            Say("multi", "Multiple windows are off: starting a new Roblox window will close the older one.", "off");
        }
    }

    void ApplyProtect(bool on)
    {
        if (on)
        {
            int locked = _loginLock.Acquire();
            if (locked > 0)
            {
                Say("protect", "Roblox's shared login files are protected while this launcher is open.");
                return;
            }

            Say("protect", "Couldn't lock Roblox's login files (a Roblox window may be open, or Roblox was never run). " +
                           "Close Roblox, then turn this on again.", "warn");
        }
        else
        {
            _loginLock.Release();
            Say("protect", "Shared login protection is off.", "off");
        }
    }

    // =================================================================== keeping awake, tray text

    /// <summary>Asks Windows to stay awake while any tool is on (and stops asking when none is).</summary>
    void UpdateKeepAwake()
    {
        if (_closing) return;
        KeepAwake.Set(_settings.KeepAwake && (_afkOn || _fishOn || _attackOn || _walkOn || _settings.RejoinOn));
    }

    /// <summary>The tray icon's tooltip: which tools are on (Windows shows at most 63 characters).</summary>
    void UpdateTrayText()
    {
        if (_closing) return;
        var on = new List<string>();
        if (_afkOn) on.Add("AFK");
        if (_fishOn) on.Add("Fish");
        if (_attackOn) on.Add("Attack");
        if (_walkOn) on.Add("Walk");
        if (_settings.RejoinOn) on.Add("Rejoin");
        string text = $"FluxFlow {AppInfo.Label}: " + (on.Count == 0 ? "nothing on" : string.Join(", ", on));
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    // =================================================================== updates

    async Task CheckForUpdateLaterAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));   // let FluxFlow finish starting first
        await CheckForUpdateAsync(manual: false);
    }

    async Task CheckForUpdateAsync(bool manual)
    {
        if (_closing) return;
        if (!Updater.Configured)
        {
            if (manual) SetStatus("This copy of FluxFlow isn't linked to a GitHub page yet, so it can't look for updates.");
            return;
        }
        if (_updateChecking) return;   // V1.5 greyed out "Check now" while looking
        _updateChecking = true;
        PushStateSoon();
        try
        {
            if (manual) SetStatus("Looking for a new version on GitHub...");
            UpdateInfo? info = await Updater.CheckAsync();
            if (info == null)
            {
                if (manual) SetStatus($"You have the newest version ({AppInfo.Label}).");
                return;
            }
            _update = info;
            string label = AppInfo.MakeLabel(info.Version);
            SetStatus($"FluxFlow {label} is available. Update it from the Settings page.");
            if (manual) await OfferUpdateAsync(info);
        }
        finally
        {
            _updateChecking = false;
        }
    }

    async Task OfferUpdateAsync(UpdateInfo info)
    {
        if (_installing) return;
        string label = AppInfo.MakeLabel(info.Version);
        string answer = await AskAsync("FluxFlow update",
            $"FluxFlow {label} is available (you have {AppInfo.Label}).\n\n" +
            "Update now? FluxFlow downloads it from GitHub, checks it, closes, puts the new files in place and starts again. " +
            "Tools that are running stop. Your accounts and settings stay.\n\n" +
            $"What's new: {info.PageUrl}",
            "info", "Yes", "No");
        if (answer != "Yes" || _installing || _closing) return;

        _installing = true;
        PushStateSoon();
        string? problem;
        try
        {
            problem = await Updater.InstallAsync(info, new Progress<string>(SetStatus));
        }
        finally
        {
            _installing = false;
        }
        if (problem != null)
        {
            SetStatus(problem);
            _ = AskAsync("FluxFlow update", problem + $"\n\nYou can download it yourself from {Updater.ReleasesPage}", "warn", "OK");
            return;
        }
        SetStatus("Installing the update: FluxFlow closes and starts again in a moment.");
        Close();
    }

    // =================================================================== files and debug pictures

    static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch
        {
            // Nothing sensible to do if Explorer can't open it.
        }
    }

    /// <summary>
    /// F9 saves at once (the game is in front). The page's button counts down first, like Scan markers, so there is
    /// time to click into the Roblox window.
    /// </summary>
    async Task SaveDebugSnapshotAsync(bool countdown)
    {
        if (countdown)
        {
            if (_snapshotCountdown) return;
            _snapshotCountdown = true;
            try
            {
                for (int i = 4; i >= 1; i--)
                {
                    SetStatus($"Click into your Roblox window now. Saving debug pictures in {i}...");
                    await Task.Delay(1000);
                }
            }
            finally
            {
                _snapshotCountdown = false;
            }
        }

        SetStatus("Saving a debug snapshot of the focused Roblox window...");
        string message = await Task.Run(() =>
        {
            string text = AutoFisher.SaveDebugSnapshot();
            string walk = AutoWalker.SaveDebug();
            string log = _walker.SaveLog();
            if (log.Length > 0) walk = (walk + " " + log).Trim();
            return walk.Length > 0 ? text + " " + walk : text;
        });
        SetStatus(message);
    }

    // =================================================================== theme

    /// <summary>app.theme: 0 dark, 1 light, 2 the same as Windows' apps.</summary>
    bool IsDarkTheme() => _settings.Theme switch
    {
        1 => false,
        2 => WindowsAppsAreDark(),
        _ => true,
    };

    /// <summary>Windows' "Choose your app mode" (Settings > Personalization > Colors).</summary>
    static bool WindowsAppsAreDark()
    {
        try
        {
            object? light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", null);
            return light is int value && value == 0;   // missing: Windows' default, light apps
        }
        catch
        {
            return true;   // can't tell: FluxFlow's own default
        }
    }

    /// <summary>
    /// The theme changed (the setting, or Windows' app mode while "Same as Windows"): the title bar, the colour under the
    /// page, and the theme the page is served with after a reload. The page switches its own colours.
    /// </summary>
    void ApplyTheme()
    {
        if (_closing) return;
        bool dark = IsDarkTheme();
        Color background = dark ? DarkBackground : LightBackground;
        BackColor = background;
        _host.InitialTheme = dark ? "dark" : "light";
        _host.SetBackground(background);
        Theme.SetTitleBar(this, dark);
    }

    /// <summary>Windows' own settings changed (raised on another thread): follow its app mode while "Same as Windows".</summary>
    void OnWindowsSettingChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) Later(() => { if (_settings.Theme == 2) ApplyTheme(); });
    }

    // =================================================================== window size

    /// <summary>CSS pixels of the page to the window's pixels, with Windows' display scaling (the app is system-DPI aware).</summary>
    static int Px(int cssPixels) => (int)Math.Round(cssPixels * DisplayScale);

    static float DetectScale()
    {
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            return Math.Max(1f, g.DpiX / 96f);
        }
        catch
        {
            return 1f;
        }
    }
}
