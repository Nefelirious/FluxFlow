using System.Text.Json;

namespace FluxFlow;

/// <summary>
/// The page's side of the window: what the page sends ("ready", "set", "do"), the state it gets back (at most 4 a second,
/// only while the window is visible), toasts (V1.5's status line) and dialogs (V1.5's message boxes).
/// Everything here runs on the window's thread.
/// </summary>
partial class MainForm
{
    static readonly TimeSpan PushGap = TimeSpan.FromMilliseconds(250);   // at most 4 states a second

    readonly StatePusher _pusher = new();
    readonly DialogBroker _dialogs = new();
    readonly Dictionary<string, Func<JsonElement, Task>> _actions = new();
    bool _pageReady;           // the page has said "ready" at least once
    bool _pageFailed;          // the page's browser couldn't start or gave up: questions use Windows' message boxes
    // The newest toast nobody may have seen: it came before the page was ready, or while FluxFlow was hidden, minimized
    // or behind the game (a hotkey: F6 refused, an F10 scan result, F9's pictures). Like V1.5's status line it waits
    // for the next look: shown again when the page is ready and when the window becomes active.
    string? _toastWaiting;
    string _lastToast = "";                          // the newest toast sent, and when (a page reload may have lost it)
    DateTime _lastToastUtc = DateTime.MinValue;
    DateTime _lastPushUtc = DateTime.MinValue;
    string? _stateProblem;     // the last error building the state (written to crash.log once)

    // =================================================================== messages from the page

    /// <summary>The page is listening (first load, reload or after a crash): it gets everything again.</summary>
    void OnPageReady()
    {
        _pageReady = true;
        _pageFailed = false;
        _host.Post(UiProtocol.Init(AppInfo.Version.ToString(3), AppInfo.Label, SettingsSchema.Describe(), UiActions.All, UiActions.Tools));
        _pusher.Reset();   // the new page has nothing yet
        PushState();
        foreach (UiDialog dialog in _dialogs.Pending) _host.Post(UiProtocol.Dialog(dialog));   // a reload never strands a question
        // A toast sent just before the reload went to the old page: send it again.
        if (_toastWaiting == null && _lastToast.Length > 0 && DateTime.UtcNow - _lastToastUtc < ToastRepeat) _toastWaiting = _lastToast;
        ShowWaitingToast();
    }

    static readonly TimeSpan ToastRepeat = TimeSpan.FromSeconds(10);   // a little longer than the page shows a toast (6 s)

    /// <summary>Alt-tab back, a click on the tray icon: the window is looked at again.</summary>
    void OnWindowActivated()
    {
        ShowWaitingToast();
        PushStateSoon();
    }

    /// <summary>Sends the waiting toast; it is done waiting once someone can see it (FluxFlow on screen and in front).</summary>
    void ShowWaitingToast()
    {
        if (_toastWaiting == null || !_pageReady || _pageFailed || _closing) return;
        _host.Post(UiProtocol.Toast(_toastWaiting));
        _lastToast = _toastWaiting;
        _lastToastUtc = DateTime.UtcNow;
        if (IsLookedAt) _toastWaiting = null;
    }

    /// <summary>
    /// FluxFlow is on screen and in front (the foreground window is this one, focus may be inside the page): a toast
    /// can be seen now. Behind the game, in the tray, minimized or under the login window it can't.
    /// </summary>
    bool IsLookedAt => IsShowing && IsHandleCreated && GetForegroundWindow() == Handle;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    /// <summary>Runs inside WebView2's event: only reads the message, the work happens a moment later.</summary>
    void OnPageMessage(string json)
    {
        if (_closing || !UiProtocol.TryParse(json, out UiIn msg) || msg.Type == "ready") return;   // ready: see OnPageReady
        Later(() => HandleMessage(msg));
    }

    /// <summary>
    /// One "set" or "do". async void like V1.5's button handlers: an unexpected error reaches FluxFlow's error report.
    /// </summary>
    async void HandleMessage(UiIn msg)
    {
        if (_closing) return;
        if (msg.Type == "set")
        {
            if (!SettingsSchema.TryApply(_settings, msg.Name, msg.Value, out string error))
            {
                _pusher.Reset();          // the same state again, so the control goes back to the real value
                PushStateSoon();          // now, or by the timer within 250 ms (well inside the page's 1.5 s)
                SetStatus(error);
                return;
            }
            ApplySetting(msg.Name);
            MarkDirty();
            PushStateSoon();
            return;
        }

        Task work = DoAsync(msg.Name, msg.Value);
        PushStateSoon();   // what the action changed straight away (a switch, "busy")
        await work;
        if (msg.Name != UiActions.DialogAnswer) MarkDirty();
        PushStateSoon();
    }

    /// <summary>The page's browser gave up: say so with a real message box (the page can't show it) and carry on.</summary>
    void OnPageFailed(string text)
    {
        _pageFailed = true;
        _dialogs.CancelAll();   // nobody can answer them on the page now: each one gets the safe answer
        MessageBox.Show(this, text, "FluxFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // =================================================================== tools, settings, actions

    /// <summary>
    /// Turns one of the 11 tools on or off: the one path for the page, the tray menu and the hotkeys. Like V1.5's switches
    /// it does nothing when the tool already is that way, and it may refuse (the tool stays off, a toast says why).
    /// </summary>
    public void SetTool(string tool, bool on)
    {
        if (_closing || !UiActions.Tools.Contains(tool) || IsToolOn(tool) == on) return;
        _notes.Remove(tool);   // a new start: the old messages don't belong to it
        switch (tool)
        {
            case "afk": _afkOn = on; ApplyAfk(); break;
            case "fish": _fishOn = on; ApplyFish(); break;
            case "attack": _attackOn = on; ApplyAttack(); break;
            case "walk": _walkOn = on; ApplyWalk(); break;
            case "xp": _settings.XpCounterOn = on; ApplyXp(); break;
            case "stuck": _settings.StuckAlertOn = on; ApplyStuck(); break;
            case "report": _settings.ReportOn = on; ApplyReport(); break;
            case "rejoin": _settings.RejoinOn = on; ApplyRejoin(); break;
            case "saver": _settings.SaverOn = on; ApplySaver(); break;
            case "multi": ApplyMultiInstance(on); break;
            case "protect": ApplyProtect(on); break;
        }
        UpdateKeepAwake();
        UpdateTrayText();
        MarkDirty();   // saver, XP counter, stuck alert, report and rejoin are saved on/off
    }

    /// <summary>Whether a tool is on (the page's switches, the tray menu's ticks).</summary>
    public bool IsToolOn(string tool) => tool switch
    {
        "afk" => _afkOn,
        "fish" => _fishOn,
        "attack" => _attackOn,
        "walk" => _walkOn,
        "xp" => _settings.XpCounterOn,
        "stuck" => _settings.StuckAlertOn,
        "report" => _settings.ReportOn,
        "rejoin" => _settings.RejoinOn,
        "saver" => _settings.SaverOn,
        "multi" => _singleton.IsHolding,
        "protect" => _loginLock.IsHolding,
        _ => false,
    };

    /// <summary>A setting the page changed (already checked and stored): give it to the tool that uses it, as V1.5's controls did.</summary>
    public void ApplySetting(string name)
    {
        switch (name)
        {
            case "afk.minutes": _afk.Interval = TimeSpan.FromMinutes(_settings.AfkMinutes); break;
            case "afk.action": _afk.Action = (AfkAction)Math.Max(0, _settings.AfkAction); break;
            case "afk.key": _afk.CustomKey = (Keys)_settings.AfkKey; break;
            case "fish.autoCast": _fisher.AutoCast = _settings.FishAutoCast; break;
            case "fish.castKey": _fisher.CastWithE = _settings.FishCastKey == 1; break;
            case "fish.reelKey": _fisher.ReelWithE = _settings.FishReelKey == 1; break;
            case "fish.lead": _fisher.LeadMs = _settings.FishLeadMs; break;
            case "saver.level": ApplySaverLevel(); break;
            case "attack.cps": _clicker.ClicksPerSecond = _settings.AttackClicksPerSecond; break;
            case "walk.mode":
            case "walk.dwell":
            case "walk.hunt":
            case "walk.attackToo":
            case "walk.avoidLava":
            case "walk.dash":
            case "walk.dashKey":
            case "walk.dashEvery":
            case "walk.mouseTurn":
            case "walk.keepWeapon":
            case "walk.weaponKey":
            case "walk.keepSprint":
            case "walk.sprintKey":
            case "walk.stopY":
            case "walk.aimX":
            case "walk.reach":
                PushWalk();
                break;
            case "walk.smart": ApplySmartHunt(); break;
            case "alerts.stuckMinutes": _watchdog.Minutes = _settings.StuckMinutes; break;
            case "alerts.noXp": ApplyNoXp(); break;
            case "alerts.noXpMinutes": _watchdog.NoXpMinutes = _settings.StuckNoXpMinutes; break;
            case "alerts.beep": _alerter.Beep = _settings.AlertBeep; break;
            case "alerts.pingId": _alerter.PingUserId = _settings.AlertPingUserId; break;
            case "report.minutes": ApplyReportMinutes(); break;
            case "app.theme": ApplyTheme(); break;
            case "app.keepAwake": UpdateKeepAwake(); break;
            default:
                if (name.StartsWith("skill", StringComparison.Ordinal)) PushSkills();
                // launch.*, route.name, alerts.shot, app.tray and app.checkUpdates are read where they are used.
                break;
        }
    }

    /// <summary>Runs one of the page's actions (UiActions.All). Arguments come from the page: each handler checks them.</summary>
    public Task DoAsync(string action, JsonElement args) =>
        _actions.TryGetValue(action, out var run) ? run(args) : Task.CompletedTask;

    void BuildActions()
    {
        void On(string name, Func<JsonElement, Task> run) => _actions[name] = run;
        void Now(string name, Action<JsonElement> run) => _actions[name] = a => { run(a); return Task.CompletedTask; };

        Now(UiActions.ToolSet, a =>
        {
            if (!ArgString(a, "tool", 16, out string tool) || !ArgBool(a, "on", out bool on)) return;
            SetTool(tool, on);
            if (IsToolOn(tool) != on) _pusher.Reset();   // refused: the next state puts the switch back at once
        });
        On(UiActions.AfkTest, _ => _afk.TickAsync(force: true));
        Now(UiActions.XpReset, _ => ResetXp());
        Now(UiActions.SmartForget, _ => ForgetSmartHunt());
        On(UiActions.RouteScan, _ => _scans > 0 ? Task.CompletedTask : ScanMarkersAsync(countdown: true));
        Now(UiActions.RouteOrder, _ => OrderRoute());
        Now(UiActions.RouteClearOrder, _ => ClearRouteOrder());
        Now(UiActions.RouteClearMarkers, _ => ClearRouteMarkers());
        Now(UiActions.RouteToggleStop, a => { if (ArgInt(a, "pin", out int pin)) ToggleStop(pin); });
        Now(UiActions.RouteSlot, a => { if (ArgInt(a, "index", out int index)) SwitchRouteSlot(index); });
        Now(UiActions.RouteResetStats, _ => ResetRouteStats());
        On(UiActions.AccountsAdd, _ => AddAccountAsync());
        On(UiActions.AccountsCheck, _ => CheckLoginsAsync());
        On(UiActions.AccountsRemove, a => ArgLong(a, "userId", out long id) ? RemoveAccountAsync(id) : Task.CompletedTask);
        Now(UiActions.AccountsSelect, a => { if (ArgLong(a, "userId", out long id) && ArgBool(a, "on", out bool on)) SelectAccount(id, on); });
        On(UiActions.LaunchStart, _ => LaunchAsync());
        Now(UiActions.LaunchCancel, _ => _launchCts?.Cancel());
        On(UiActions.WindowsClose, a => ArgInt(a, "pid", out int pid) ? CloseWindowAsync(pid) : Task.CompletedTask);
        On(UiActions.WindowsCloseAll, _ => CloseAllAsync());
        Now(UiActions.AlertsWebhook, a => { if (ArgString(a, "url", 2000, out string url)) SaveWebhook(url); });
        On(UiActions.AlertsTest, _ => SendTestAlertAsync());
        On(UiActions.ReportNow, _ => SendReportAsync(manual: true));
        On(UiActions.UpdateCheck, _ => CheckForUpdateAsync(manual: true));
        On(UiActions.UpdateInstall, _ => _update == null ? Task.CompletedTask : OfferUpdateAsync(_update));
        Now(UiActions.FilesOpenData, _ => OpenFolder(AppPaths.DataDir));
        Now(UiActions.FilesOpenDebug, _ => OpenFolder(Path.Combine(AppPaths.DataDir, "debug")));
        On(UiActions.DebugSnapshot, _ => SaveDebugSnapshotAsync(countdown: true));
        Now(UiActions.DialogAnswer, a => { if (ArgInt(a, "id", out int id) && ArgString(a, "button", 64, out string button)) AnswerDialog(id, button); });

#if DEBUG
        var missing = UiActions.All.Where(name => !_actions.ContainsKey(name)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException("The window has no handler for these page actions: " + string.Join(", ", missing));
#endif
    }

    // ---- reading an action's arguments (they come from the page: wrong types and missing ones are ignored)

    static bool ArgInt(JsonElement args, string name, out int value)
    {
        value = 0;
        return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out JsonElement e) &&
               e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value);
    }

    static bool ArgLong(JsonElement args, string name, out long value)
    {
        value = 0;
        return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out JsonElement e) &&
               e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value);
    }

    static bool ArgBool(JsonElement args, string name, out bool value)
    {
        value = false;
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement e)) return false;
        if (e.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = e.GetBoolean();
        return true;
    }

    static bool ArgString(JsonElement args, string name, int maxLength, out string value)
    {
        value = "";
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement e) ||
            e.ValueKind != JsonValueKind.String) return false;
        value = e.GetString() ?? "";
        return value.Length <= maxLength;
    }

    // =================================================================== state out

    /// <summary>The window is on screen (not minimized, not hidden in the tray): only then does the page get states.</summary>
    bool IsShowing => Visible && WindowState != FormWindowState.Minimized;

    /// <summary>Sends the page the state when it changed. Called by the 250 ms timer and after the page's messages.</summary>
    void PushState()
    {
        if (_closing || !_pageReady || !IsShowing) return;
        string json;
        try
        {
            json = UiProtocol.State(BuildState());
        }
        catch (Exception ex)
        {
            // Never every 250 ms into the error report: note it once and keep the tools running.
            string problem = ex.GetType().Name + ": " + ex.Message;
            if (problem != _stateProblem)
            {
                _stateProblem = problem;
                try { File.AppendAllText(Path.Combine(AppPaths.DataDir, "crash.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} state: {ex}\r\n\r\n"); }
                catch { /* logging must never break the window */ }
            }
            return;
        }
        string? send = _pusher.Take(json, true);
        if (send == null) return;
        _host.Post(send);
        _lastPushUtc = DateTime.UtcNow;
    }

    /// <summary>Right after a change: send now, unless a state went out less than 250 ms ago (then the timer sends it).</summary>
    void PushStateSoon()
    {
        if (DateTime.UtcNow - _lastPushUtc >= PushGap) PushState();
    }

    // =================================================================== saving

    /// <summary>Something worth keeping changed: the settings file is written 2 seconds after the last change.</summary>
    void MarkDirty()
    {
        if (_closing) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void SaveSettings()
    {
        KeepRouteSlot();
        _settings.MobBook = _walker.Book.Export();
        _settings.Save();
    }

    // =================================================================== toasts and dialogs

    /// <summary>V1.5's status line: a toast on the page. Safe from any thread.</summary>
    public void SetStatus(string text)
    {
        if (_closing) return;
        if (InvokeRequired)
        {
            Later(() => SetStatus(text));
            return;
        }
        if (_pageReady && !_pageFailed)
        {
            _host.Post(UiProtocol.Toast(text));
            _lastToast = text;
            _lastToastUtc = DateTime.UtcNow;
        }
        // Nobody can see it now (no page yet, or FluxFlow hidden, minimized or behind the game): it waits for the next look.
        _toastWaiting = _pageReady && !_pageFailed && IsLookedAt ? null : text;
    }

    /// <summary>A tool's own message: a toast, and it stays in that tool's status line. Safe from any thread.</summary>
    void ToolLog(string tool, string text, string kind = "ok")
    {
        if (_closing) return;
        if (InvokeRequired)
        {
            Later(() => ToolLog(tool, text, kind));
            return;
        }
        Say(tool, text, kind);
    }

    /// <summary>A message about a tool: it stays in the tool's status line (until the tool is switched again) and is toasted.</summary>
    void Say(string tool, string text, string kind = "ok")
    {
        _notes[tool] = (text, kind);
        SetStatus(text);
    }

    /// <summary>V1.5's warning box: a dialog with OK. Nothing waits for it.</summary>
    public void Warn(string text)
    {
        if (_closing) return;
        if (InvokeRequired)
        {
            Later(() => Warn(text));
            return;
        }
        _ = AskAsync("FluxFlow", text, "warn", "OK");
    }

    /// <summary>
    /// Shows a question on the page (V1.5's message boxes) and waits for the answer: one of the buttons, or "" when the
    /// window closes first. Only an answer that is exactly one of the buttons counts (the page is not trusted).
    /// UI thread only.
    /// </summary>
    public async Task<string> AskAsync(string title, string text, string kind, params string[] buttons)
    {
        string[] expected = buttons.Length == 0 ? new[] { "OK" } : buttons;   // the page shows OK on a dialog without buttons
        if (_closing) return "";
        if (_pageFailed) return AskWithMessageBox(title, text, kind, expected);

        (int id, Task<string> answer) = _dialogs.Open(title, text, buttons, kind);
        _host.Post(UiProtocol.Dialog(new UiDialog(id, title, text, buttons, kind)));   // or on "ready", if the page isn't yet
        string button = await answer;
        return expected.Contains(button, StringComparer.Ordinal) ? button : "";
    }

    /// <summary>The page's answer to a dialog: only for a dialog that is open, and only one of its buttons.</summary>
    void AnswerDialog(int id, string button)
    {
        UiDialog? open = _dialogs.Pending.FirstOrDefault(d => d.Id == id);
        if (open == null) return;
        string[] allowed = open.Buttons.Length == 0 ? new[] { "OK" } : open.Buttons;
        if (!allowed.Contains(button, StringComparer.Ordinal)) return;
        _dialogs.Answer(id, button);
    }

    /// <summary>When the page can't show questions any more: Windows' own message box, as in V1.5.</summary>
    string AskWithMessageBox(string title, string text, string kind, string[] buttons)
    {
        bool yesNo = buttons.Contains("Yes") && buttons.Contains("No");
        MessageBoxIcon icon = kind switch
        {
            "warn" => MessageBoxIcon.Warning,
            "question" => MessageBoxIcon.Question,
            _ => MessageBoxIcon.Information,
        };
        DialogResult result = MessageBox.Show(this, text, title, yesNo ? MessageBoxButtons.YesNo : MessageBoxButtons.OK, icon);
        if (yesNo) return result == DialogResult.Yes ? "Yes" : "No";
        return buttons[0];
    }

    /// <summary>Runs a call on the window's thread a moment later; dropped once the window is closing or gone.</summary>
    void Later(Action call)
    {
        if (_closing || IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                if (!_closing) call();
            });
        }
        catch (InvalidOperationException)
        {
            // The window is closing.
        }
    }
}
