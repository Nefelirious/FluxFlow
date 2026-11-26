namespace FluxFlow;

/// <summary>The stuck alert and its Discord webhook, the progress report, auto-rejoin, and who is in a game (presence).</summary>
partial class MainForm
{
    string _webhookUrl = "";                       // the Discord webhook address (saved encrypted; never sent to the page)
    DateTime _nextReportUtc = DateTime.MaxValue;
    DateTime _lastReportUtc = DateTime.UtcNow;
    long _lastReportGained;
    int _lastReportLevelUps;
    bool _presenceBusy, _rejoinBusy, _reportSending, _alertTesting;

    // =================================================================== stuck alert

    void ApplyStuck()
    {
        _watchdog.Enabled = _settings.StuckAlertOn;
        _watchdog.Minutes = _settings.StuckMinutes;

        SetStatus(_settings.StuckAlertOn
            ? $"Stuck alert is on: you'll be alerted if Auto-fish or Auto-attack does nothing for {_settings.StuckMinutes} min" +
              (!_settings.StuckNoXpOn ? "." : _settings.XpCounterOn ? $", or no XP comes in for {_settings.StuckNoXpMinutes} min."
                  : ". Turn on the XP counter (Progress page) to be warned when no XP comes in too.")
            : "Stuck alert is off.");
    }

    void ApplyNoXp()
    {
        _watchdog.NoXpOn = _settings.StuckNoXpOn;
        if (_settings.StuckNoXpOn && !_settings.XpCounterOn) SetStatus("The no-XP alert needs the XP counter (Progress page) switched on.");
    }

    /// <summary>
    /// A new Discord webhook address from the page (or "" to remove it). It is saved encrypted and never sent back; one that
    /// isn't a Discord webhook is refused, so "Saved" on the page always means alerts can reach Discord.
    /// </summary>
    void SaveWebhook(string url)
    {
        url = url.Trim();
        if (url.Length > 0 && !Alerter.IsValidWebhook(url))
        {
            SetStatus("That Discord webhook address isn't valid (it should start with https://discord.com/api/webhooks/).");
            return;
        }
        _webhookUrl = url;
        _alerter.WebhookUrl = url;
        _settings.SetWebhook(url);
        SetStatus(url.Length > 0 ? "Discord webhook saved." : "Discord webhook removed.");
    }

    async Task SendTestAlertAsync()
    {
        if (_alertTesting) return;   // V1.5 greyed out the button while sending
        _alerter.WebhookUrl = _webhookUrl;
        _alerter.PingUserId = _settings.AlertPingUserId.Trim();
        _alerter.Beep = _settings.AlertBeep;

        _alertTesting = true;
        try
        {
            string result = await _alerter.SendAsync($"FluxFlow test alert ({DateTime.Now:HH:mm}). If you can read this, alerts work.");
            SetStatus("Test alert: " + result + ".");
        }
        finally
        {
            _alertTesting = false;
        }
    }

    // =================================================================== progress report

    /// <summary>The tools that are on, as short phrases for the report.</summary>
    List<string> RunningTools()
    {
        var list = new List<string>();
        if (_afkOn) list.Add("Anti-AFK");
        if (_fishOn) list.Add("Auto-fish");
        if (_walkOn)
        {
            string name = ActiveSlot?.Name ?? "route";
            string pause = _walker.PauseReason;
            list.Add($"Auto-walk ({name}{(_settings.WalkHunt ? ", hunting" : "")})" + (pause.Length > 0 ? $" waiting: {pause}" : ""));
        }
        if (_attackOn) list.Add("Auto-attack");
        if (_settings.RejoinOn) list.Add("Auto-rejoin");
        return list;
    }

    async Task SendReportAsync(bool manual)
    {
        if (manual && _reportSending) return;   // V1.5 greyed out "Send a report now" while one was on its way
        _alerter.WebhookUrl = _webhookUrl;
        DateTime now = DateTime.UtcNow;
        XpTracker.Snapshot xp = _xp.Tracker.Get(now);
        string text = ProgressReport.Build(new ProgressReport.Input(
            DateTime.Now, xp, _settings.XpCounterOn,
            Math.Max(0, xp.Gained - _lastReportGained), Math.Max(0, xp.LevelUps - _lastReportLevelUps),
            now - _lastReportUtc, RunningTools(), RobloxApi.GetInstances().Count));
        if (!manual)
        {
            _lastReportUtc = now;
            _lastReportGained = xp.Gained;
            _lastReportLevelUps = xp.LevelUps;
        }

        _reportSending = true;
        try
        {
            byte[]? picture = _settings.AlertScreenshot ? await Task.Run(() => GameShot.Capture()) : null;
            string result = await _alerter.SendReportAsync(text, picture);
            string said = (manual ? "Report: " : $"Progress report {DateTime.Now:HH:mm}: ") + result + ".";
            if (_settings.ReportOn && !manual) _notes["report"] = (said, "ok");
            SetStatus(said);
        }
        finally
        {
            _reportSending = false;
        }
    }

    void ApplyReport()
    {
        if (_settings.ReportOn)
        {
            DateTime now = DateTime.UtcNow;
            XpTracker.Snapshot xp = _xp.Tracker.Get(now);
            _lastReportUtc = now;
            _lastReportGained = xp.Gained;
            _lastReportLevelUps = xp.LevelUps;
            _nextReportUtc = now.AddMinutes(_settings.ReportMinutes);
            _reportTimer.Start();
            SetStatus(_webhookUrl.Length == 0
                ? "Progress report is on, but it needs a Discord webhook address (stuck alert card above)."
                : $"Progress report is on: one every {_settings.ReportMinutes} min, the first at {DateTime.Now.AddMinutes(_settings.ReportMinutes):HH:mm}.");
        }
        else
        {
            _reportTimer.Stop();
            _nextReportUtc = DateTime.MaxValue;
        }
    }

    void ApplyReportMinutes()
    {
        if (_settings.ReportOn) _nextReportUtc = _lastReportUtc.AddMinutes(_settings.ReportMinutes);
    }

    async Task ReportTickAsync()
    {
        if (!_settings.ReportOn || DateTime.UtcNow < _nextReportUtc) return;
        _nextReportUtc = DateTime.UtcNow.AddMinutes(_settings.ReportMinutes);
        await SendReportAsync(manual: false);
    }

    // =================================================================== auto-rejoin

    void ApplyRejoin()
    {
        if (_settings.RejoinOn)
        {
            _rejoin.ForgetGone(RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet());
            _robloxLogs.Poll(DateTime.UtcNow);
            _rejoinTimer.Start();
            int known = RobloxApi.GetInstances().Count(i => _rejoin.IsTracked(i.Pid));
            SetStatus($"Auto-rejoin is on. It watches {known} Roblox window(s) started from FluxFlow." +
                      (known == 0 ? " Start your accounts from the Accounts page so it knows how to rejoin them." : ""));
        }
        else
        {
            _rejoinTimer.Stop();
            SetStatus("Auto-rejoin is off.");
        }
        UpdateKeepAwake();
    }

    async Task RejoinTickAsync()
    {
        if (_rejoinBusy || !_settings.RejoinOn) return;
        _rejoinBusy = true;
        try
        {
            await Task.Run(() => _robloxLogs.Poll(DateTime.UtcNow));
            var alive = RobloxApi.GetInstances().Select(i => i.Pid).ToHashSet();
            foreach (RejoinBrain.Decision d in _rejoin.Decide(DateTime.UtcNow, alive, _robloxLogs.ForUser, _presence.Get))
                await HandleRejoinAsync(d);
        }
        catch (Exception ex)
        {
            RejoinLog("auto-rejoin problem: " + ex.Message);
        }
        finally
        {
            _rejoinBusy = false;
        }
    }

    async Task HandleRejoinAsync(RejoinBrain.Decision d)
    {
        if (d.Kind == RejoinBrain.Act.GiveUp)
        {
            string stop = $"`{d.Name}`: auto-rejoin stopped trying, because {d.Why}. ({DateTime.Now:HH:mm})";
            RejoinLog(stop);
            Say("rejoin", stop.Replace("`", ""), "warn");
            await _alerter.SendAsync(stop);
            return;
        }
        if (!_rejoinPlans.TryGetValue(d.UserId, out var plan))
        {
            RejoinLog($"{d.Name}: {d.Why}, but FluxFlow doesn't know how it was launched");
            return;
        }

        string text = $"`{d.Name}`: {d.Why}. Rejoining. ({DateTime.Now:HH:mm})";
        RejoinLog(text);
        Say("rejoin", text.Replace("`", ""));
        _rejoin.Rejoined(d.UserId, DateTime.UtcNow);

        try
        {
            if (d.Kind == RejoinBrain.Act.CloseAndRejoin)
            {
                await Task.Run(() => RobloxApi.Close(d.Pid));
                await Task.Delay(3000);
            }
            var beforePids = RobloxApi.GetInstances().Select(x => x.Pid).ToHashSet();
            string ticket = await RobloxApi.GetAuthTicketAsync(plan.Account);
            RobloxApi.Launch(ticket, plan.Target);
            _ = TrackNewWindowAsync(plan.Account, plan.Target, beforePids);
            _alerter.WebhookUrl = _webhookUrl;
            _ = _alerter.SendReportAsync(text);
        }
        catch (Exception ex)
        {
            string failed = $"`{d.Name}`: rejoining failed ({ex.Message}). ({DateTime.Now:HH:mm})";
            RejoinLog(failed);
            Say("rejoin", failed.Replace("`", ""), "warn");
            await _alerter.SendAsync(failed);
        }
    }

    /// <summary>Notes for troubleshooting auto-rejoin: %LOCALAPPDATA%\FluxFlow\rejoin.log</summary>
    static void RejoinLog(string line)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppPaths.DataDir, "rejoin.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line.Replace("`", "")}\r\n");
        }
        catch { /* logging must never break the feature */ }
    }

    // =================================================================== presence

    /// <summary>Asks Roblox once a minute which saved accounts are in a game (the dots on the Accounts page).</summary>
    async Task RefreshPresenceAsync()
    {
        if (_presenceBusy) return;
        _presenceBusy = true;
        try
        {
            var ids = _store.Accounts.Select(a => a.UserId).Where(id => id > 0).Distinct().ToList();
            Dictionary<long, int> latest = await RobloxApi.GetPresenceAsync(ids);
            if (latest.Count == 0) return;   // Roblox didn't answer: keep what we had
            _presence.Update(latest, DateTime.UtcNow);
        }
        finally
        {
            _presenceBusy = false;
        }
    }
}
