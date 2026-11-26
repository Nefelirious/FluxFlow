namespace FluxFlow;

/// <summary>Anti-AFK, Auto-fish, Auto-attack with its skills, the background saver and the XP counter.</summary>
partial class MainForm
{
    bool _afkOn, _fishOn, _attackOn;   // V1.5's switches (not saved: these tools always start off)

    // =================================================================== Anti-AFK

    void ApplyAfk()
    {
        if (_afkOn)
        {
            _afk.MarkAllDue();   // windows that are already open get their first key press soon
            _afkTimer.Start();
            SetStatus($"Anti-AFK is on: about every {_settings.AfkMinutes} min each Roblox window is briefly " +
                      "focused and gets a key press. It waits while you're using the PC. Keep the PC awake and unlocked.");
        }
        else
        {
            _afkTimer.Stop();
            SetStatus("Anti-AFK is off.");
        }
    }

    // =================================================================== background saver

    void ApplySaver()
    {
        if (_settings.SaverOn)
        {
            _saver.Level = (SaverLevel)Math.Max(0, _settings.SaverLevel);
            _saver.Start();
            _saverTimer.Start();
        }
        else
        {
            _saverTimer.Stop();
            _saver.Stop();
            SetStatus("Background saver is off. All Roblox windows are back to normal priority.");
        }
    }

    void ApplySaverLevel()
    {
        _saver.Level = (SaverLevel)Math.Max(0, _settings.SaverLevel);
        if (_saver.IsRunning)
        {
            _saver.Stop();    // put everything back to normal, then apply the new strength
            _saver.Start();
        }
    }

    // =================================================================== auto-fish

    void ApplyFish()
    {
        if (_fishOn)
        {
            if (_walkOn) SetTool("walk", false);       // walking would pull you away from the water
            if (_attackOn) SetTool("attack", false);   // clicks would spoil the fishing minigame

            _fisher.AutoCast = _settings.FishAutoCast;
            _fisher.LeadMs = _settings.FishLeadMs;
            _fisher.CastWithE = _settings.FishCastKey == 1;
            _fisher.ReelWithE = _settings.FishReelKey == 1;
            _fisher.Start();

            SetStatus("Auto-fish is on. Click into the Roblox window you're fishing in: it ties itself to that window and " +
                      "ignores the others. F8 turns it off." +
                      (_settings.FishAutoCast
                          ? $" Auto-cast presses {(_settings.FishCastKey == 1 ? "E" : "B")} whenever a prompt box like \"Cast\" is on screen, so only use it at your fishing spot."
                          : ""));
        }
        else
        {
            _fisher.Stop();
            SetStatus("Auto-fish is off.");
        }
    }

    // =================================================================== auto-attack

    void ApplyAttack()
    {
        if (_attackOn)
        {
            if (_fishOn) SetTool("fish", false);   // clicks would spoil the fishing minigame

            _clicker.ClicksPerSecond = _settings.AttackClicksPerSecond;
            PushSkills();
            _clicker.Start();

            int skillCount = Skills().Count(s => s.On);
            SetStatus("Auto-attack is on" + (skillCount > 0 ? $" with {skillCount} skill(s)" : "") +
                      ". It acts while a Roblox window is in front and your mouse pointer is inside it. F7 turns it off.");
        }
        else
        {
            _clicker.Stop();   // says "Auto-attack stopped" itself
        }
    }

    /// <summary>The 6 skill slots.</summary>
    IEnumerable<SkillSlot> Skills() => _settings.Skills.Take(Settings.SkillSlotCount);

    /// <summary>Gives Auto-attack the skills that are switched on (key + cooldown).</summary>
    void PushSkills()
    {
        _clicker.SetSkills(Skills()
            .Where(s => s.On && s.Key != 0)
            .Select(s => ((Keys)s.Key, s.CooldownSeconds)));
    }

    // =================================================================== XP counter

    void ApplyXp()
    {
        if (_settings.XpCounterOn) _xp.Start();
        else _xp.Stop();
    }

    void ResetXp()
    {
        _xp.Tracker.Reset();
        SetStatus("Session XP counter reset.");
    }
}
