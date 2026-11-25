using System.Diagnostics;

namespace FluxFlow;

sealed class MainForm : Form
{
    // ---- services (the working parts, unchanged) -----------------------------------------------------------
    readonly AccountStore _store = new();
    readonly Settings _settings = Settings.Load();
    readonly SingletonGuard _singleton = new();
    readonly LoginFileLock _loginLock = new();
    readonly AntiAfk _afk = new();
    readonly AutoFisher _fisher = new();
    readonly AutoClicker _clicker = new();
    readonly Alerter _alerter = new();
    readonly StuckWatchdog _watchdog;
    // Which Roblox window (process id) belongs to which account, for windows opened by this launcher.
    readonly Dictionary<int, (string Name, DateTime? Started)> _pidAccounts = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    readonly System.Windows.Forms.Timer _afkTimer = new() { Interval = 5000 };
    readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 5000 };

    CancellationTokenSource? _launchCts;
    bool _suppress;                 // stops switch handlers from re-running while we flip a switch in code
    List<int> _shownPids = new();   // which Roblox windows the Windows page currently lists

    // ---- shell: sidebar, pages, footer ----------------------------------------------------------------------
    readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    readonly Label _status = new() { AutoSize = false, Text = "Ready." };
    readonly NavItem[] _nav = new NavItem[7];
    readonly Control[] _pages = new Control[7];
    readonly StatusPill _multiPill = new();

    // ---- Accounts page ---------------------------------------------------------------------------------------
    readonly RowList _accountList = new() { EmptyText = "No accounts yet. Click \"Add account\" and sign in to Roblox." };
    readonly RoundButton _checkBtn = new() { Text = "Check logins", Kind = ButtonKind.Secondary };
    readonly FieldBox _place = new() { PlaceholderText = "Place ID or roblox.com/games/... link" };
    readonly FieldBox _private = new() { PlaceholderText = "Private server link (optional)" };
    readonly FieldBox _job = new() { PlaceholderText = "Public server (job) ID (optional)" };
    readonly StepperBox _delay = new() { Minimum = 3, Maximum = 120, Value = 6, Suffix = " s" };
    readonly RoundButton _launch = new() { Text = "Launch", Kind = ButtonKind.Primary };
    readonly RoundButton _cancel = new() { Text = "Cancel", Kind = ButtonKind.Secondary, Enabled = false };

    // ---- Windows page ----------------------------------------------------------------------------------------
    readonly RowList _runningList = new() { EmptyText = "No Roblox windows are running." };
    readonly Label _runningSubtitle = new()
    {
        Text = "No Roblox windows are running", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true,
        Margin = new Padding(0, Theme.S(3), 0, 0)
    };
    readonly ToggleSwitch _multi = new() { Checked = true };

    // ---- Tools page: Anti-AFK --------------------------------------------------------------------------------
    readonly ToggleSwitch _afkOn = new();
    readonly StepperBox _afkMinutes = new() { Minimum = 1, Maximum = 15, Value = 5, Suffix = " min" };
    readonly SegmentedControl _afkAction = new();
    readonly KeyCaptureBox _afkKey = new();
    readonly FieldBox _afkKeyField;
    readonly RoundButton _afkTest = new() { Text = "Test now", Kind = ButtonKind.Secondary };

    // ---- Tools page: Auto-fish -------------------------------------------------------------------------------
    readonly ToggleSwitch _fishOn = new();
    readonly ToggleSwitch _fishCast = new();
    readonly SegmentedControl _fishCastKey = new();
    readonly SegmentedControl _fishReelKey = new();
    readonly StepperBox _fishLead = new() { Minimum = 0, Maximum = 250, Value = 40, Suffix = " ms" };

    // ---- AFK page: Auto-attack with skills; Alerts page: Stuck alert ----------------------------------------
    /// <summary>The three controls of one skill slot: on/off, which key, and its cooldown.</summary>
    sealed class SkillControls
    {
        public readonly ToggleSwitch On = new();
        public readonly KeyCaptureBox Key = new();
        public readonly FieldBox KeyField;
        public readonly StepperBox Cooldown = new() { Minimum = 1, Maximum = 600, Value = 10, Suffix = " s" };

        public SkillControls()
        {
            KeyField = new FieldBox(Key) { Width = Theme.S(120), Margin = new Padding(0, 0, Theme.S(10), 0) };
        }
    }

    readonly SkillControls[] _skillRows = Enumerable.Range(0, 6).Select(_ => new SkillControls()).ToArray();

    readonly XpMeter _xp = new();
    readonly ToggleSwitch _xpOn = new();
    readonly Label _xpTotal = new()
    {
        Text = "+0 XP", Font = Theme.Title, ForeColor = Theme.TextStrong, AutoSize = true,
        Margin = new Padding(0, 0, Theme.S(24), 0), Anchor = AnchorStyles.Left
    };
    readonly Label _xpDetails = new()
    {
        Text = "", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Left,
        MaximumSize = new Size(Theme.S(540), 0)
    };
    readonly RoundButton _xpReset = new() { Text = "Reset", Kind = ButtonKind.Secondary };
    readonly System.Windows.Forms.Timer _xpTimer = new() { Interval = 1000 };
    readonly ToggleSwitch _attackOn = new();
    readonly StepperBox _attackRate = new() { Minimum = 1, Maximum = 20, Value = 8, Suffix = " /s" };
    readonly ToggleSwitch _stuckOn = new();
    readonly StepperBox _stuckMinutes = new() { Minimum = 1, Maximum = 60, Value = 5, Suffix = " min" };
    readonly ToggleSwitch _noXpOn = new() { Checked = true };
    readonly StepperBox _noXpMinutes = new() { Minimum = 2, Maximum = 120, Value = 5, Suffix = " min", Step = 1 };
    readonly ToggleSwitch _alertBeep = new() { Checked = true };
    readonly FieldBox _webhook = new() { PlaceholderText = "Discord webhook address (optional)" };
    readonly FieldBox _pingId = new() { PlaceholderText = "Your Discord user ID" };
    readonly RoundButton _alertTest = new() { Text = "Send test alert", Kind = ButtonKind.Secondary };
    readonly ToggleSwitch _rejoinOn = new();
    readonly RejoinBrain _rejoin = new();
    readonly PresenceTracker _presence = new();
    readonly System.Windows.Forms.Timer _presenceTimer = new() { Interval = 60_000 };
    bool _presenceBusy;
    readonly RobloxLogWatcher _robloxLogs = new(RobloxLogWatcher.DefaultFolder);
    readonly Dictionary<long, (Account Account, LaunchTarget Target)> _rejoinPlans = new();   // how each account was launched
    readonly System.Windows.Forms.Timer _rejoinTimer = new() { Interval = 5000 };
    bool _rejoinBusy;
    readonly ToggleSwitch _reportOn = new();
    readonly StepperBox _reportMinutes = new() { Minimum = 15, Maximum = 240, Value = 60, Suffix = " min", Step = 15 };
    readonly ToggleSwitch _alertShot = new() { Checked = true };
    readonly RoundButton _reportNow = new() { Text = "Send a report now", Kind = ButtonKind.Secondary };
    readonly System.Windows.Forms.Timer _reportTimer = new() { Interval = 30_000 };
    DateTime _nextReportUtc = DateTime.MaxValue;
    DateTime _lastReportUtc = DateTime.UtcNow;
    long _lastReportGained;
    int _lastReportLevelUps;

    // ---- Walk page ---------------------------------------------------------------------------------------------
    readonly AutoWalker _walker = new();
    readonly RouteMap _route = new();                 // the route on screen (the walker copies it when it starts)
    List<SavedRoute> _routes = new();                 // the saved route slots (one per area)
    int _activeRoute;
    bool _loadingRoute;                               // true while a slot is put into the controls
    readonly SegmentedControl _routeSlot = new();
    readonly FieldBox _routeName = new() { PlaceholderText = "Name of this route" };
    readonly RouteStatsMeter _routeStats = new();
    DateTime _lastStatsTick = DateTime.UtcNow;
    readonly Label _routeStatsText = new()
    {
        Text = "", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Left,
        Margin = new Padding(0, Theme.S(6), Theme.S(10), 0), MaximumSize = new Size(Theme.S(560), 0)
    };
    readonly RoundButton _routeStatsReset = new() { Text = "Reset this route's XP/h", Kind = ButtonKind.Ghost };
    readonly RouteMapPanel _routePanel = new() { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(6), 0, 0) };
    readonly RoundButton _scanBtn = new() { Text = "Scan markers (F10)", Kind = ButtonKind.Primary };
    readonly RoundButton _orderBtn = new() { Text = "Order by distance", Kind = ButtonKind.Secondary };
    readonly RoundButton _clearOrderBtn = new() { Text = "Clear order", Kind = ButtonKind.Secondary };
    readonly RoundButton _clearMarkersBtn = new() { Text = "Clear markers", Kind = ButtonKind.Secondary };
    readonly Label _routeInfo = new()
    {
        Text = "", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Left,
        Margin = new Padding(Theme.S(10), Theme.S(8), 0, 0)
    };
    readonly ToggleSwitch _walkOn = new();
    readonly SegmentedControl _walkMode = new();
    readonly StepperBox _walkDwell = new() { Minimum = 0, Maximum = 600, Value = 3, Suffix = " s", Step = 1 };
    readonly ToggleSwitch _walkHunt = new();
    readonly ToggleSwitch _walkAttack = new() { Checked = true };
    readonly ToggleSwitch _smartHunt = new();
    readonly Label _smartStats = new()
    {
        Text = "", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Left,
        Margin = new Padding(0, Theme.S(4), 0, 0), MaximumSize = new Size(Theme.S(720), 0)
    };
    readonly RoundButton _smartReset = new() { Text = "Forget what it learned", Kind = ButtonKind.Ghost };
    readonly StepperBox _walkStop = new() { Minimum = 450, Maximum = 760, Value = 625, Step = 5 };
    readonly StepperBox _walkAim = new() { Minimum = 1000, Maximum = 1400, Value = 1230, Step = 10 };
    readonly StepperBox _walkReach = new() { Minimum = 1, Maximum = 20, Value = 4, Suffix = " px", Step = 1 };
    readonly Label _walkStatus = new()
    {
        Text = "Off.", Font = Theme.Body, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Left,
        MaximumSize = new Size(Theme.S(560), 0)
    };
    readonly System.Windows.Forms.Timer _walkTimer = new() { Interval = 500 };
    bool _walkStartedAttack;     // Auto-walk switched Auto-attack on, so it switches it off again

    // ---- Tools page: Background saver ------------------------------------------------------------------------
    readonly BackgroundSaver _saver = new();
    readonly ToggleSwitch _saverOn = new();
    readonly SegmentedControl _saverLevel = new();
    readonly System.Windows.Forms.Timer _saverTimer = new() { Interval = 2000 };

    // ---- Settings page ---------------------------------------------------------------------------------------
    readonly ToggleSwitch _protect = new();
    readonly ToggleSwitch _keepAwake = new() { Checked = true };
    readonly NotifyIcon _tray = new();
    readonly ToggleSwitch _checkUpdates = new() { Checked = true };
    readonly RoundButton _checkNow = new() { Text = "Check now", Kind = ButtonKind.Secondary };
    readonly Label _versionLabel = new();
    readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 12 * 60 * 60 * 1000 };
    UpdateInfo? _update;
    bool _trayTipShown;
    readonly ToggleSwitch _trayOnMinimize = new() { Checked = true };

    public MainForm()
    {
        Text = $"FluxFlow {AppInfo.Label}";
        if (Theme.AppIcon != null) Icon = Theme.AppIcon;
        AutoScaleMode = AutoScaleMode.None;   // sizes are scaled by Theme.S() instead
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        MinimumSize = new Size(Theme.S(880), Theme.S(640));
        ClientSize = new Size(Theme.S(1000), Theme.S(700));
        StartPosition = FormStartPosition.CenterScreen;

        _afkKeyField = new FieldBox(_afkKey) { Width = Theme.S(140), Margin = new Padding(0, 0, Theme.S(12), 0) };
        _watchdog = new StuckWatchdog(_fisher, _clicker, _alerter) { Walker = _walker };
        _clicker.Gate = () => !_walker.IsRunning || _walker.AttackGateOpen;   // while walking, click only when a monster is in reach
        _routePanel.Map = _route;
        _walker.Map = _route;

        _pages[0] = BuildAccountsPage();
        _pages[1] = BuildWindowsPage();
        _pages[2] = BuildToolsPage();
        _pages[3] = BuildAfkPage();
        _pages[4] = BuildWalkPage();
        _pages[5] = BuildAlertsPage();
        _pages[6] = BuildSettingsPage();
        foreach (Control page in _pages) _content.Controls.Add(page);

        // Docking order matters: the filling area first, then the bottom strip, then the left sidebar.
        Controls.Add(_content);
        Controls.Add(BuildFooter());
        Controls.Add(BuildSidebar());

        LoadSettingsIntoControls();
        WireEvents();
        BuildTray();
        ShowPage(0);
    }

    // =================================================================== tray icon

    /// <summary>
    /// The icon next to the clock: right-click for a menu with the tools, click to open FluxFlow. When "Minimizing hides
    /// FluxFlow to the tray" is on, minimizing takes FluxFlow off the taskbar; the hotkeys keep working.
    /// </summary>
    void BuildTray()
    {
        _tray.Icon = Theme.AppIcon ?? SystemIcons.Application;
        _tray.Text = $"FluxFlow {AppInfo.Label}";

        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open FluxFlow") { Font = new Font(menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => RestoreFromTray();
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());

        var toggles = new (string Text, ToggleSwitch Switch)[]
        {
            ("Anti-AFK", _afkOn), ("Auto-fish (F8)", _fishOn), ("Auto-attack (F7)", _attackOn),
            ("Auto-walk (F6)", _walkOn), ("Auto-rejoin", _rejoinOn), ("Progress report", _reportOn)
        };
        var items = new List<(ToolStripMenuItem Item, ToggleSwitch Switch)>();
        foreach (var (text, sw) in toggles)
        {
            var item = new ToolStripMenuItem(text) { CheckOnClick = false };
            item.Click += (_, _) => sw.Checked = !sw.Checked;
            menu.Items.Add(item);
            items.Add((item, sw));
        }
        menu.Items.Add(new ToolStripSeparator());
        var exit = new ToolStripMenuItem("Exit FluxFlow");
        exit.Click += (_, _) => Close();
        menu.Items.Add(exit);
        menu.Opening += (_, _) =>
        {
            foreach (var (item, sw) in items) item.Checked = sw.Checked;
        };

        _tray.ContextMenuStrip = menu;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
        _tray.Visible = true;

        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && _trayOnMinimize.Checked)
            {
                Hide();
                if (!_trayTipShown)
                {
                    _trayTipShown = true;
                    _tray.ShowBalloonTip(4000, "FluxFlow is still running",
                        "It's down here next to the clock. Click the icon to open it again; the hotkeys keep working.", ToolTipIcon.Info);
                }
            }
        };
    }

    void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    /// <summary>The tray icon's tooltip: which tools are on (Windows shows at most 63 characters).</summary>
    void UpdateTrayText()
    {
        var on = new List<string>();
        if (_afkOn.Checked) on.Add("AFK");
        if (_fishOn.Checked) on.Add("Fish");
        if (_attackOn.Checked) on.Add("Attack");
        if (_walkOn.Checked) on.Add("Walk");
        if (_rejoinOn.Checked) on.Add("Rejoin");
        string text = $"FluxFlow {AppInfo.Label}: " + (on.Count == 0 ? "nothing on" : string.Join(", ", on));
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    // =================================================================== building the window

    static TableLayoutPanel NewPage(params RowStyle[] rows)
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = rows.Length,
            BackColor = Theme.Window,
            Padding = new Padding(Theme.S(28), Theme.S(24), Theme.S(28), Theme.S(16))
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (RowStyle row in rows) page.RowStyles.Add(row);
        return page;
    }

    static Label Title(string text) => new()
    {
        Text = text, Font = Theme.Title, ForeColor = Theme.TextStrong, AutoSize = true, Margin = Padding.Empty
    };

    static Label Subtitle(string text) => new()
    {
        Text = text, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, Theme.S(3), 0, 0)
    };

    static Label Hint(string text, int width) => new()
    {
        Text = text, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true,
        MaximumSize = new Size(Theme.S(width), 0), Margin = new Padding(0, Theme.S(3), 0, 0)
    };

    /// <summary>A small caption placed next to a control in a row.</summary>
    static Label Cap(string text) => new()
    {
        Text = text, Font = Theme.Body, ForeColor = Theme.Muted, AutoSize = true,
        Margin = new Padding(0, Theme.S(6), Theme.S(10), 0)
    };

    /// <summary>Bold heading with a muted explanation underneath, for the top of a card.</summary>
    static Control CardTitle(string title, string hint)
    {
        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            BackColor = Theme.Window, Margin = Padding.Empty, Anchor = AnchorStyles.Left
        };
        flow.Controls.Add(new Label
        {
            Text = title, Font = Theme.Heading, ForeColor = Theme.TextStrong, AutoSize = true, Margin = Padding.Empty
        });
        flow.Controls.Add(Hint(hint, 560));
        return flow;
    }

    static Control PageHeader(string title, Label subtitle, params Control[] actions)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1,
            BackColor = Theme.Window, Margin = new Padding(0, 0, 0, Theme.S(18))
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var left = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            BackColor = Theme.Window, Margin = Padding.Empty, Anchor = AnchorStyles.Left
        };
        left.Controls.Add(Title(title));
        left.Controls.Add(subtitle);

        var right = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true,
            BackColor = Theme.Window, Margin = Padding.Empty, Anchor = AnchorStyles.Right
        };
        foreach (Control action in actions)
        {
            action.Margin = new Padding(Theme.S(8), 0, 0, 0);
            right.Controls.Add(action);
        }

        table.Controls.Add(left, 0, 0);
        table.Controls.Add(right, 1, 0);
        return table;
    }

    Control BuildSidebar()
    {
        var side = new TableLayoutPanel
        {
            Dock = DockStyle.Left, Width = Theme.S(188), BackColor = Theme.Sidebar,
            ColumnCount = 1, RowCount = 11,
            Padding = new Padding(Theme.S(10), Theme.S(14), Theme.S(10), Theme.S(10))
        };
        side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        side.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(52)));
        side.Controls.Add(new Label
        {
            Text = "FluxFlow", Font = Theme.Heading, ForeColor = Theme.TextStrong, BackColor = Theme.Sidebar,
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Theme.S(10), 0, 0, 0)
        }, 0, 0);

        string[] names = { "Accounts", "Windows", "Tools", "AFK", "Walk", "Alerts", "Settings" };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var item = new NavItem { Text = names[i], Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(2)) };
            item.Click += (_, _) => ShowPage(index);
            _nav[i] = item;

            side.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(42)));
            side.Controls.Add(item, 0, i + 1);
        }

        side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // empty space pushes the status to the bottom

        side.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(36)));
        _multiPill.Dock = DockStyle.Fill;
        side.Controls.Add(_multiPill, 0, 9);

        side.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(26)));
        _versionLabel.Text = $"{AppInfo.Label} · Made by Nefeli";
        _versionLabel.Font = Theme.Small;
        _versionLabel.ForeColor = Theme.Muted;
        _versionLabel.BackColor = Theme.Sidebar;
        _versionLabel.Dock = DockStyle.Fill;
        _versionLabel.TextAlign = ContentAlignment.MiddleLeft;
        _versionLabel.Padding = new Padding(Theme.S(10), 0, 0, 0);
        _versionLabel.Click += async (_, _) => { if (_update != null) await OfferUpdateAsync(_update); };
        side.Controls.Add(_versionLabel, 0, 10);

        return side;
    }

    Control BuildFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Bottom, Height = Theme.S(62), BackColor = Theme.Sidebar,
            Padding = new Padding(Theme.S(28), Theme.S(8), Theme.S(28), Theme.S(8))
        };

        _status.Dock = DockStyle.Fill;
        _status.Font = Theme.Small;
        _status.ForeColor = Theme.Muted;
        _status.BackColor = Theme.Sidebar;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        footer.Controls.Add(_status);
        return footer;
    }

    Control BuildAccountsPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Percent, 100),
            new RowStyle(SizeType.Absolute, Theme.S(170)));

        var add = new RoundButton { Text = "Add account", Kind = ButtonKind.Primary };
        add.Click += async (_, _) => await AddAccountAsync();
        _checkBtn.Click += async (_, _) => await CheckLoginsAsync();
        page.Controls.Add(PageHeader("Accounts", Subtitle("Tick the accounts you want to launch."), _checkBtn, add), 0, 0);

        var listCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0, 0, 0, Theme.S(14)) };
        _accountList.Dock = DockStyle.Fill;
        listCard.Controls.Add(_accountList);
        page.Controls.Add(listCard, 0, 1);

        page.Controls.Add(BuildLaunchCard(), 0, 2);
        return page;
    }

    Control BuildLaunchCard()
    {
        var card = new Card { Dock = DockStyle.Fill };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(46)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(46)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _place.Dock = DockStyle.Fill;
        _place.Margin = new Padding(0, 0, Theme.S(8), Theme.S(12));
        _private.Dock = DockStyle.Fill;
        _private.Margin = new Padding(Theme.S(8), 0, 0, Theme.S(12));
        _job.Dock = DockStyle.Fill;
        _job.Margin = new Padding(0, 0, Theme.S(8), Theme.S(12));
        grid.Controls.Add(_place, 0, 0);
        grid.Controls.Add(_private, 1, 0);
        grid.Controls.Add(_job, 0, 1);

        var delayRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window,
            Margin = new Padding(Theme.S(8), 0, 0, Theme.S(12))
        };
        delayRow.Controls.Add(Cap("Delay between launches"));
        delayRow.Controls.Add(_delay);
        grid.Controls.Add(delayRow, 1, 1);

        // Right-to-left flow: the first control added ends up furthest right.
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            BackColor = Theme.Window, Margin = Padding.Empty
        };
        _launch.Margin = new Padding(Theme.S(8), 0, 0, 0);
        buttons.Controls.Add(_launch);
        buttons.Controls.Add(_cancel);
        grid.Controls.Add(buttons, 0, 2);
        grid.SetColumnSpan(buttons, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildWindowsPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Percent, 100),
            new RowStyle(SizeType.Absolute, Theme.S(100)));

        var closeAll = new RoundButton { Text = "Close all", Kind = ButtonKind.Secondary };
        closeAll.Click += async (_, _) => await CloseAllAsync();
        page.Controls.Add(PageHeader("Windows", _runningSubtitle, closeAll), 0, 0);

        var listCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0, 0, 0, Theme.S(14)) };
        _runningList.Dock = DockStyle.Fill;
        listCard.Controls.Add(_runningList);
        page.Controls.Add(listCard, 0, 1);

        var multiCard = new Card { Dock = DockStyle.Fill };
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Window };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        row.Controls.Add(CardTitle("Allow multiple Roblox windows",
            "Keeps older windows open when you start another one. Start FluxFlow before the first Roblox window."), 0, 0);
        _multi.Anchor = AnchorStyles.Right;
        row.Controls.Add(_multi, 1, 0);
        multiCard.Controls.Add(row);
        page.Controls.Add(multiCard, 0, 2);

        return page;
    }

    Control BuildToolsPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Absolute, Theme.S(142)),
            new RowStyle(SizeType.Absolute, Theme.S(172)),
            new RowStyle(SizeType.Absolute, Theme.S(132)),
            new RowStyle(SizeType.Percent, 100));

        page.Controls.Add(PageHeader("Tools", Subtitle("Extras for staying in the game.")), 0, 0);
        page.Controls.Add(BuildAfkCard(), 0, 1);
        page.Controls.Add(BuildFishCard(), 0, 2);
        page.Controls.Add(BuildSaverCard(), 0, 3);
        return page;
    }

    Control BuildAfkCard()
    {
        var card = new Card { Dock = DockStyle.Fill };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Anti-AFK",
            "Roblox kicks idle windows after about 20 minutes. This briefly focuses each window and presses a key."), 0, 0);
        _afkOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_afkOn, 1, 0);

        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _afkMinutes.Margin = new Padding(0, 0, Theme.S(12), 0);
        _afkAction.Margin = new Padding(0, 0, Theme.S(12), 0);
        _afkTest.Margin = Padding.Empty;
        row.Controls.Add(Cap("Press every"));
        row.Controls.Add(_afkMinutes);
        row.Controls.Add(_afkAction);
        row.Controls.Add(_afkKeyField);
        row.Controls.Add(_afkTest);
        grid.Controls.Add(row, 0, 1);
        grid.SetColumnSpan(row, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildFishCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(14), 0, 0) };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Auto-fish",
            "Plays the fishing minigame by watching the screen. F8 turns it on or off from anywhere."), 0, 0);
        _fishOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_fishOn, 1, 0);

        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _fishCast.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
        _fishCastKey.Margin = new Padding(0, 0, Theme.S(20), 0);
        _fishReelKey.Margin = new Padding(0, 0, Theme.S(20), 0);
        _fishLead.Margin = Padding.Empty;
        row.Controls.Add(Cap("Reel with"));
        row.Controls.Add(_fishReelKey);
        row.Controls.Add(_fishCast);
        row.Controls.Add(Cap("Also cast with"));
        row.Controls.Add(_fishCastKey);
        row.Controls.Add(Cap("Reaction lead"));
        row.Controls.Add(_fishLead);
        grid.Controls.Add(row, 0, 1);
        grid.SetColumnSpan(row, 2);

        var note = Hint("It ties itself to the first Roblox window you bring to the front after turning it on, and ignores your other " +
                        "windows. If something doesn't work, press F9 in the game to save a debug screenshot.", 700);
        grid.Controls.Add(note, 0, 2);
        grid.SetColumnSpan(note, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildSaverCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(14), 0, 0) };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Background saver",
            "Keeps the Roblox window you're using at full speed and slows the others, so many accounts take less from your PC."), 0, 0);
        _saverOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_saverOn, 1, 0);

        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _saverLevel.Margin = Padding.Empty;
        row.Controls.Add(Cap("Strength"));
        row.Controls.Add(_saverLevel);
        var note = Hint("Light lowers CPU priority. Strong also uses Windows efficiency mode and low memory priority.", 520);
        note.Margin = new Padding(Theme.S(14), Theme.S(8), 0, 0);
        row.Controls.Add(note);
        grid.Controls.Add(row, 0, 1);
        grid.SetColumnSpan(row, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildAfkPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Absolute, Theme.S(360)),
            new RowStyle(SizeType.Absolute, Theme.S(168)),
            new RowStyle(SizeType.Percent, 100));

        page.AutoScroll = true;
        page.Controls.Add(PageHeader("AFK", Subtitle("Farm while you're away from the keyboard.")), 0, 0);
        page.Controls.Add(BuildAttackCard(), 0, 1);
        page.Controls.Add(BuildXpCard(), 0, 2);
        return page;
    }

    Control BuildWalkPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Absolute, Theme.S(418)),
            new RowStyle(SizeType.Absolute, Theme.S(400)),
            new RowStyle(SizeType.Absolute, Theme.S(290)),
            new RowStyle(SizeType.Percent, 100));
        page.AutoScroll = true;

        page.Controls.Add(PageHeader("Walk", Subtitle("Walk and hunt on its own while you're away. Needs Shift-Lock in the game.")), 0, 0);
        page.Controls.Add(BuildRouteCard(), 0, 1);
        page.Controls.Add(BuildWalkCard(), 0, 2);
        page.Controls.Add(BuildSmartHuntCard(), 0, 3);
        return page;
    }

    Control BuildSmartHuntCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(14), 0, 0) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(72)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));

        grid.Controls.Add(CardTitle("Smart hunting (test)",
            "When Hunt is on: go for the monster that gives the most XP per second, counting the walk there, instead of the nearest one. " +
            "It learns this by itself while you hunt (needs the XP counter on). It tells monster types apart by the width and colour " +
            "of their name, it doesn't read the text. Off: nearest monster first, as before."), 0, 0);
        _smartHunt.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_smartHunt, 1, 0);

        grid.Controls.Add(_smartStats, 0, 1);
        grid.SetColumnSpan(_smartStats, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty };
        _smartReset.Margin = Padding.Empty;
        buttons.Controls.Add(_smartReset);
        grid.Controls.Add(buttons, 0, 2);
        grid.SetColumnSpan(buttons, 2);

        card.Controls.Add(grid);
        return card;
    }

    /// <summary>One line per monster type smart hunting has learned about.</summary>
    string SmartHuntSummary()
    {
        var kinds = _walker.Book.Kinds.Where(k => k.Seconds >= 1).OrderByDescending(k => k.Kills).Take(6).ToList();
        if (kinds.Count == 0)
            return "Nothing learned yet: turn on Hunt and the XP counter, and let it fight a few monsters.";
        var lines = new List<string> { "What it learned (per monster type):" };
        foreach (MobBook.Kind k in kinds)
        {
            string name = $"{(k.Warm ? "orange" : "cream")} name, {k.Width:0} px wide";
            if (k.Kills >= MobBook.MinKills)
                lines.Add($"\u2022 {name}: {k.Xp / (double)k.Kills:N0} XP per kill, {k.FightSeconds / k.Kills:0.0} s of fighting per kill ({k.Kills} kills)");
            else if (k.Seconds >= MobBook.GiveUpSeconds)
                lines.Add($"\u2022 {name}: {k.Kills} kills in {k.Seconds:0} s, skipped when something better is around");
            else
                lines.Add($"\u2022 {name}: still learning ({k.Kills} kills so far)");
        }
        return string.Join("\n", lines);
    }

    Control BuildRouteCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(14)) };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(86)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Route",
            "Your map markers are the stops. In the game, stand where markers show on the minimap and press F10. Walk a bit so some " +
            "of the same markers stay on the minimap and scan again to add more. Then click the dots below in the order to walk."), 0, 0);

        var slots = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _routeSlot.Margin = new Padding(0, 0, Theme.S(14), 0);
        _routeName.Width = Theme.S(200);
        _routeName.Margin = Padding.Empty;
        slots.Controls.Add(Cap("Saved routes"));
        slots.Controls.Add(_routeSlot);
        slots.Controls.Add(_routeName);
        grid.Controls.Add(slots, 0, 1);

        var stats = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _routeStatsReset.Margin = Padding.Empty;
        stats.Controls.Add(_routeStatsText);
        stats.Controls.Add(_routeStatsReset);
        grid.Controls.Add(stats, 0, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty
        };
        foreach (RoundButton b in new[] { _scanBtn, _orderBtn, _clearOrderBtn, _clearMarkersBtn })
        {
            b.Margin = new Padding(0, 0, Theme.S(10), 0);
            buttons.Controls.Add(b);
        }
        buttons.Controls.Add(_routeInfo);
        grid.Controls.Add(buttons, 0, 3);

        grid.Controls.Add(_routePanel, 0, 4);
        card.Controls.Add(grid);
        return card;
    }

    Control BuildWalkCard()
    {
        var card = new Card { Dock = DockStyle.Fill };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(34)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Auto-walk",
            "Walks your route and/or chases monsters. F6 turns it on or off from anywhere. The Roblox window must be in front."), 0, 0);
        _walkOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_walkOn, 1, 0);

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty };
        _walkMode.Margin = new Padding(0, 0, Theme.S(20), 0);
        _walkDwell.Margin = Padding.Empty;
        row1.Controls.Add(_walkMode);
        row1.Controls.Add(Cap("Wait at each stop"));
        row1.Controls.Add(_walkDwell);
        grid.Controls.Add(row1, 0, 1);
        grid.SetColumnSpan(row1, 2);

        var row2 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty };
        _walkHunt.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
        row2.Controls.Add(_walkHunt);
        row2.Controls.Add(Cap("Hunt: walk up to monsters I can see (use this in Purgatory)"));
        grid.Controls.Add(row2, 0, 3);
        grid.SetColumnSpan(row2, 2);

        var row3 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty };
        _walkAttack.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
        row3.Controls.Add(_walkAttack);
        row3.Controls.Add(Cap("Turn on Auto-attack too (it only clicks when a monster is close, or at a stop)"));
        grid.Controls.Add(row3, 0, 4);
        grid.SetColumnSpan(row3, 2);

        var row4 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty };
        _walkStop.Margin = new Padding(0, 0, Theme.S(16), 0);
        _walkAim.Margin = new Padding(0, 0, Theme.S(16), 0);
        _walkReach.Margin = Padding.Empty;
        row4.Controls.Add(Cap("Stop at"));
        row4.Controls.Add(_walkStop);
        row4.Controls.Add(Cap("Aim at"));
        row4.Controls.Add(_walkAim);
        row4.Controls.Add(Cap("Stop is reached within"));
        row4.Controls.Add(_walkReach);
        grid.Controls.Add(row4, 0, 4);
        grid.SetColumnSpan(row4, 2);

        _walkStatus.Margin = new Padding(0, Theme.S(6), 0, 0);
        grid.Controls.Add(_walkStatus, 0, 5);
        grid.SetColumnSpan(_walkStatus, 2);

        var note = Hint("Where monsters come to you: make a route with just one marker where you want to stand, and turn on Hunt. " +
                        "It turns to the monsters and walks back to the marker when it gets knocked away. " +
                        "Shift-Lock must be on: the character turns with the camera and the minimap arrow shows where it faces. " +
                        "At the start it turns the camera a little to learn how fast the arrow keys turn. It only looks at the screen " +
                        "and presses W, S, Space and the arrow keys. Stop at / Aim at / Stop is reached within are fine tuning: a " +
                        "higher Stop at stops closer to a monster, Aim at is where on the screen a monster straight ahead shows. " +
                        "Measured for a 2560x1440 window. If it does something odd, press F9 in the game and send the pictures from the debug folder.", 700);
        grid.Controls.Add(note, 0, 6);
        grid.SetColumnSpan(note, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildAlertsPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Absolute, Theme.S(344)),
            new RowStyle(SizeType.Absolute, Theme.S(176)),
            new RowStyle(SizeType.Absolute, Theme.S(150)),
            new RowStyle(SizeType.Percent, 100));
        page.AutoScroll = true;

        page.Controls.Add(PageHeader("Alerts", Subtitle("Get warned when something stops working while you're away.")), 0, 0);
        page.Controls.Add(BuildAlertCard(), 0, 1);
        page.Controls.Add(BuildReportCard(), 0, 2);
        page.Controls.Add(BuildRejoinCard(), 0, 3);
        return page;
    }

    Control BuildRejoinCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(14), 0, 0) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Auto-rejoin",
            "If a Roblox window crashes, or is stuck on \"Disconnected\", the account joins the same server again by itself."), 0, 0);
        _rejoinOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_rejoinOn, 1, 0);

        var note = Hint("Works for windows started from FluxFlow's Accounts page. It notices a disconnect from Roblox's own log " +
                        "files and waits 40 seconds first, because a teleport looks the same for a moment. Windows you close in " +
                        "FluxFlow, or games you leave with Leave, are not rejoined. At most 6 times an hour per account. You get a " +
                        "Discord message each time (if a webhook is set). After a rejoin you may have to turn Shift-Lock on again.", 700);
        grid.Controls.Add(note, 0, 1);
        grid.SetColumnSpan(note, 2);
        card.Controls.Add(grid);
        return card;
    }

    void ApplyRejoin()
    {
        if (_rejoinOn.Checked)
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
            _presenceTimer.Stop();
            _updateTimer.Stop();
            SetStatus("Auto-rejoin is off.");
        }
        UpdateKeepAwake();
    }

    async Task RejoinTickAsync()
    {
        if (_rejoinBusy || !_rejoinOn.Checked) return;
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
            SetStatus(stop.Replace("`", ""));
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
        SetStatus(text.Replace("`", ""));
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
            _alerter.WebhookUrl = _webhook.Text.Trim();
            _ = _alerter.SendReportAsync(text);
        }
        catch (Exception ex)
        {
            string failed = $"`{d.Name}`: rejoining failed ({ex.Message}). ({DateTime.Now:HH:mm})";
            RejoinLog(failed);
            SetStatus(failed.Replace("`", ""));
            await _alerter.SendAsync(failed);
        }
    }

    // =================================================================== updates

    async Task CheckForUpdateLaterAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));   // let FluxFlow finish starting first
        await CheckForUpdateAsync(manual: false);
    }

    async Task CheckForUpdateAsync(bool manual)
    {
        if (!Updater.Configured)
        {
            if (manual) SetStatus("This copy of FluxFlow isn't linked to a GitHub page yet, so it can't look for updates.");
            return;
        }
        _checkNow.Enabled = false;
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
            _versionLabel.Text = $"{label} available · click to update";
            _versionLabel.ForeColor = Theme.AccentHover;
            _versionLabel.Cursor = Cursors.Hand;
            SetStatus($"FluxFlow {label} is available. Click the version at the bottom left to update.");
            if (manual) await OfferUpdateAsync(info);
        }
        finally
        {
            _checkNow.Enabled = true;
        }
    }

    async Task OfferUpdateAsync(UpdateInfo info)
    {
        string label = AppInfo.MakeLabel(info.Version);
        var answer = MessageBox.Show(this,
            $"FluxFlow {label} is available (you have {AppInfo.Label}).\n\n" +
            "Update now? FluxFlow downloads it from GitHub, checks it, closes, puts the new files in place and starts again. " +
            "Tools that are running stop. Your accounts and settings stay.\n\n" +
            $"What's new: {info.PageUrl}",
            "FluxFlow update", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer != DialogResult.Yes) return;

        string? problem = await Updater.InstallAsync(info, new Progress<string>(SetStatus));
        if (problem != null)
        {
            SetStatus(problem);
            MessageBox.Show(this, problem + $"\n\nYou can download it yourself from {Updater.ReleasesPage}", "FluxFlow update",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SetStatus("Installing the update: FluxFlow closes and starts again in a moment.");
        Close();
    }

    /// <summary>Asks Roblox once a minute which saved accounts are in a game, and shows it on the Accounts page.</summary>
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
            foreach (AccountRow row in _accountList.Rows.OfType<AccountRow>())
                if (latest.TryGetValue(row.Account.UserId, out int type)) row.SetPresence(type);
        }
        finally
        {
            _presenceBusy = false;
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

    Control BuildReportCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(14), 0, 0) };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Progress report",
            "Sends a short Discord message with your XP, XP per hour and what is running, so you can check from your phone."), 0, 0);
        _reportOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_reportOn, 1, 0);

        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty };
        _reportMinutes.Margin = new Padding(0, 0, Theme.S(20), 0);
        _alertShot.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
        _reportNow.Margin = new Padding(Theme.S(10), 0, 0, 0);
        row.Controls.Add(Cap("Every"));
        row.Controls.Add(_reportMinutes);
        row.Controls.Add(_alertShot);
        row.Controls.Add(Cap("Add a picture of the game"));
        row.Controls.Add(_reportNow);
        grid.Controls.Add(row, 0, 1);
        grid.SetColumnSpan(row, 2);

        var note = Hint("Uses the Discord webhook from the stuck alert above. Reports don't beep or ping you; alerts still do. " +
                        "The picture shows only the Roblox window (it is also added to stuck alerts when switched on).", 700);
        grid.Controls.Add(note, 0, 2);
        grid.SetColumnSpan(note, 2);

        card.Controls.Add(grid);
        return card;
    }

    /// <summary>The tools that are on, as short phrases for the report.</summary>
    List<string> RunningTools()
    {
        var list = new List<string>();
        if (_afkOn.Checked) list.Add("Anti-AFK");
        if (_fishOn.Checked) list.Add("Auto-fish");
        if (_walkOn.Checked)
        {
            string name = _activeRoute < _routes.Count ? _routes[_activeRoute].Name : "route";
            string pause = _walker.PauseReason;
            list.Add($"Auto-walk ({name}{(_walkHunt.Checked ? ", hunting" : "")})" + (pause.Length > 0 ? $" waiting: {pause}" : ""));
        }
        if (_attackOn.Checked) list.Add("Auto-attack");
        if (_rejoinOn.Checked) list.Add("Auto-rejoin");
        return list;
    }

    async Task SendReportAsync(bool manual)
    {
        _alerter.WebhookUrl = _webhook.Text.Trim();
        DateTime now = DateTime.UtcNow;
        XpTracker.Snapshot xp = _xp.Tracker.Get(now);
        string text = ProgressReport.Build(new ProgressReport.Input(
            DateTime.Now, xp, _xpOn.Checked,
            Math.Max(0, xp.Gained - _lastReportGained), Math.Max(0, xp.LevelUps - _lastReportLevelUps),
            now - _lastReportUtc, RunningTools(), RobloxApi.GetInstances().Count));
        if (!manual)
        {
            _lastReportUtc = now;
            _lastReportGained = xp.Gained;
            _lastReportLevelUps = xp.LevelUps;
        }

        _reportNow.Enabled = false;
        try
        {
            byte[]? picture = _alertShot.Checked ? await Task.Run(() => GameShot.Capture()) : null;
            string result = await _alerter.SendReportAsync(text, picture);
            SetStatus((manual ? "Report: " : $"Progress report {DateTime.Now:HH:mm}: ") + result + ".");
        }
        finally
        {
            _reportNow.Enabled = true;
        }
    }

    void ApplyReport()
    {
        if (_reportOn.Checked)
        {
            DateTime now = DateTime.UtcNow;
            XpTracker.Snapshot xp = _xp.Tracker.Get(now);
            _lastReportUtc = now;
            _lastReportGained = xp.Gained;
            _lastReportLevelUps = xp.LevelUps;
            _nextReportUtc = now.AddMinutes((double)_reportMinutes.Value);
            _reportTimer.Start();
            SetStatus(_webhook.Text.Trim().Length == 0
                ? "Progress report is on, but it needs a Discord webhook address (stuck alert card above)."
                : $"Progress report is on: one every {(int)_reportMinutes.Value} min, the first at {DateTime.Now.AddMinutes((double)_reportMinutes.Value):HH:mm}.");
        }
        else
        {
            _reportTimer.Stop();
            _rejoinTimer.Stop();
            _settings.RejoinOn = _rejoinOn.Checked;
            _nextReportUtc = DateTime.MaxValue;
        }
    }

    Control BuildAttackCard()
    {
        var card = new Card { Dock = DockStyle.Fill };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(28)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(142)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Auto-attack",
            "Clicks the left mouse button over and over to kill monsters. F7 turns it on or off from anywhere."), 0, 0);
        _attackOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_attackOn, 1, 0);

        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _attackRate.Margin = Padding.Empty;
        row.Controls.Add(Cap("Clicks per second"));
        row.Controls.Add(_attackRate);
        grid.Controls.Add(row, 0, 1);
        grid.SetColumnSpan(row, 2);

        var skillsLabel = Cap("Skills: switch on, choose the key, and set its cooldown in seconds");
        grid.Controls.Add(skillsLabel, 0, 2);
        grid.SetColumnSpan(skillsLabel, 2);

        var skills = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        foreach (SkillControls skill in _skillRows)
        {
            var slot = new FlowLayoutPanel
            {
                AutoSize = true, WrapContents = false, BackColor = Theme.Window,
                Margin = new Padding(0, 0, Theme.S(18), Theme.S(4))
            };
            skill.On.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
            skill.Cooldown.Margin = Padding.Empty;
            slot.Controls.Add(skill.On);
            slot.Controls.Add(skill.KeyField);
            slot.Controls.Add(skill.Cooldown);
            skills.Controls.Add(slot);
        }
        grid.Controls.Add(skills, 0, 3);
        grid.SetColumnSpan(skills, 2);

        var note = Hint("Each skill you switch on is pressed whenever its cooldown has passed, between the clicks. It can't see " +
                        "whether a skill is really ready, so add a second or two to a cooldown if a skill sometimes fails. " +
                        "It only works while a Roblox window is in front and your mouse pointer is inside it. It doesn't walk " +
                        "or aim, so stand where monsters come to you. It can't run together with Auto-fish: turning one on " +
                        "turns the other off.", 700);
        grid.Controls.Add(note, 0, 4);
        grid.SetColumnSpan(note, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildXpCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(14), 0, 0) };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var title = CardTitle("Session XP",
            "Counts the XP you gain by reading the EXP line on your screen. It only works while the game is in front.");
        grid.Controls.Add(title, 0, 0);
        grid.SetColumnSpan(title, 2);
        _xpOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_xpOn, 2, 0);

        grid.Controls.Add(_xpTotal, 0, 1);
        grid.Controls.Add(_xpDetails, 1, 1);
        _xpReset.Anchor = AnchorStyles.Right;
        _xpReset.Margin = Padding.Empty;
        grid.Controls.Add(_xpReset, 2, 1);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildAlertCard()
    {
        var card = new Card { Dock = DockStyle.Fill };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, BackColor = Theme.Window };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(44)));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CardTitle("Stuck alert",
            "Warns you when Auto-fish or Auto-attack has stopped doing anything, so you don't come back to a wasted night."), 0, 0);
        _stuckOn.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_stuckOn, 1, 0);

        var row1 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _stuckMinutes.Margin = new Padding(0, 0, Theme.S(20), 0);
        _alertBeep.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
        row1.Controls.Add(Cap("Alert after"));
        row1.Controls.Add(_stuckMinutes);
        row1.Controls.Add(_alertBeep);
        row1.Controls.Add(Cap("Beep on this PC"));
        grid.Controls.Add(row1, 0, 1);
        grid.SetColumnSpan(row1, 2);

        var rowXp = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _noXpOn.Margin = new Padding(0, Theme.S(4), Theme.S(10), 0);
        _noXpMinutes.Margin = new Padding(0, 0, Theme.S(10), 0);
        rowXp.Controls.Add(_noXpOn);
        rowXp.Controls.Add(Cap("Also when no XP comes in for"));
        rowXp.Controls.Add(_noXpMinutes);
        rowXp.Controls.Add(Cap("while Auto-attack or Auto-walk is on (needs the XP counter)"));
        grid.Controls.Add(rowXp, 0, 2);
        grid.SetColumnSpan(rowXp, 2);

        var row2 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _webhook.Width = Theme.S(380);
        _webhook.Margin = new Padding(0, 0, Theme.S(12), 0);
        _alertTest.Margin = Padding.Empty;
        row2.Controls.Add(_webhook);
        row2.Controls.Add(_alertTest);
        grid.Controls.Add(row2, 0, 2);
        grid.SetColumnSpan(row2, 2);

        var row3 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Window, Margin = Padding.Empty
        };
        _pingId.Width = Theme.S(260);
        _pingId.Margin = new Padding(0, 0, Theme.S(12), 0);
        row3.Controls.Add(_pingId);
        row3.Controls.Add(Cap("Discord user ID to ping (optional)"));
        grid.Controls.Add(row3, 0, 3);
        grid.SetColumnSpan(row3, 2);

        var note = Hint("Phone alerts: in Discord open Server Settings > Integrations > Webhooks > New Webhook, copy its address and " +
                        "paste it above. To be pinged as well, turn on Developer Mode (Settings > Advanced), right-click your name " +
                        "and choose Copy User ID. The webhook is saved encrypted. Alerts name the Roblox account when you opened " +
                        "that window from FluxFlow. You get one alert, then up to 3 reminders 15 minutes apart.", 700);
        grid.Controls.Add(note, 0, 4);
        grid.SetColumnSpan(note, 2);

        card.Controls.Add(grid);
        return card;
    }

    Control BuildSettingsPage()
    {
        var page = NewPage(
            new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.Absolute, Theme.S(110)),
            new RowStyle(SizeType.Absolute, Theme.S(150)),
            new RowStyle(SizeType.Absolute, Theme.S(130)),
            new RowStyle(SizeType.Absolute, Theme.S(120)),
            new RowStyle(SizeType.Percent, 100));
        page.AutoScroll = true;

        page.Controls.Add(PageHeader("Settings", Subtitle("Options and where your files are kept.")), 0, 0);

        var protectCard = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(14)) };
        var protectRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Window };
        protectRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        protectRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        protectRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        protectRow.Controls.Add(CardTitle("Protect shared login (experimental)",
            "All Roblox windows share two login files, which can cause teleport error 773. This locks them while FluxFlow " +
            "is open. Turn it on before you start Roblox."), 0, 0);
        _protect.Anchor = AnchorStyles.Right;
        protectRow.Controls.Add(_protect, 1, 0);
        protectCard.Controls.Add(protectRow);
        page.Controls.Add(protectCard, 0, 1);

        var awayCard = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(14)) };
        var awayGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = Theme.Window };
        awayGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        awayGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        awayGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));
        awayGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));
        awayGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        awayGrid.Controls.Add(new Label
        {
            Text = "Keep the PC and screen awake while a tool is on", Font = Theme.Body, ForeColor = Theme.Text,
            AutoSize = true, Anchor = AnchorStyles.Left
        }, 0, 0);
        _keepAwake.Anchor = AnchorStyles.Right;
        awayGrid.Controls.Add(_keepAwake, 1, 0);
        awayGrid.Controls.Add(new Label
        {
            Text = "Minimizing FluxFlow hides it to the tray (next to the clock)", Font = Theme.Body, ForeColor = Theme.Text,
            AutoSize = true, Anchor = AnchorStyles.Left
        }, 0, 1);
        _trayOnMinimize.Anchor = AnchorStyles.Right;
        awayGrid.Controls.Add(_trayOnMinimize, 1, 1);
        var awayNote = Hint("A sleeping PC or a dark screen stops every tool. This asks Windows to stay awake only while Anti-AFK, " +
                            "Auto-fish, Auto-attack, Auto-walk or Auto-rejoin is on; your power settings are not changed.", 700);
        awayGrid.Controls.Add(awayNote, 0, 2);
        awayGrid.SetColumnSpan(awayNote, 2);
        awayCard.Controls.Add(awayGrid);
        page.Controls.Add(awayCard, 0, 2);

        var updCard = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(14)) };
        var updGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Theme.Window };
        updGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        updGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        updGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        updGrid.Controls.Add(CardTitle("Updates",
            $"You have FluxFlow {AppInfo.Label}. When a new version is on GitHub, FluxFlow tells you and only updates if you say yes. " +
            "Every download is checked against its checksum first."), 0, 0);
        _checkUpdates.Anchor = AnchorStyles.Right;
        updGrid.Controls.Add(_checkUpdates, 1, 0);
        var updRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty };
        _checkNow.Margin = Padding.Empty;
        updRow.Controls.Add(_checkNow);
        updGrid.Controls.Add(updRow, 0, 1);
        updGrid.SetColumnSpan(updRow, 2);
        updCard.Controls.Add(updGrid);
        page.Controls.Add(updCard, 0, 3);

        var filesCard = new Card { Dock = DockStyle.Fill };
        var filesGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Window };
        filesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filesGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(54)));
        filesGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        filesGrid.Controls.Add(CardTitle("Files",
            "Saved accounts (encrypted), settings and logs are kept in %LOCALAPPDATA%\\FluxFlow."), 0, 0);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty
        };
        var openData = new RoundButton { Text = "Open data folder", Kind = ButtonKind.Secondary };
        var openDebug = new RoundButton { Text = "Open debug snapshots", Kind = ButtonKind.Secondary };
        openData.Margin = new Padding(0, 0, Theme.S(8), 0);
        openDebug.Margin = Padding.Empty;   // the default margin pushed this button down and clipped both
        openData.Click += (_, _) => OpenFolder(AppPaths.DataDir);
        openDebug.Click += (_, _) => OpenFolder(Path.Combine(AppPaths.DataDir, "debug"));
        buttons.Controls.Add(openData);
        buttons.Controls.Add(openDebug);
        filesGrid.Controls.Add(buttons, 0, 1);
        filesCard.Controls.Add(filesGrid);
        page.Controls.Add(filesCard, 0, 4);

        return page;
    }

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

    void ShowPage(int index)
    {
        for (int i = 0; i < _pages.Length; i++)
        {
            _nav[i].Selected = i == index;
            _pages[i].Visible = i == index;
        }
    }

    void LoadSettingsIntoControls()
    {
        _place.Text = _settings.PlaceId;
        _delay.Value = Math.Clamp(_settings.DelaySeconds, 3, 120);

        _afkMinutes.Value = Math.Clamp(_settings.AfkMinutes, 1, 15);
        _afkAction.Items = new[] { "Jump", "Step", "Custom key" };
        _afkAction.SelectedIndex = Math.Clamp(_settings.AfkAction, 0, 2);
        _afkKey.SetKey(_settings.AfkKey != 0 ? (Keys)_settings.AfkKey : Keys.Space);
        _afkKeyField.Visible = _afkAction.SelectedIndex == 2;
        _afk.Interval = TimeSpan.FromMinutes((double)_afkMinutes.Value);
        _afk.CustomKey = _afkKey.Key;
        _afk.Action = (AfkAction)_afkAction.SelectedIndex;

        _fishLead.Value = Math.Clamp(_settings.FishLeadMs, 0, 250);
        _fisher.LeadMs = (int)_fishLead.Value;
        _fishReelKey.Items = new[] { "B", "E" };
        _fishReelKey.SelectedIndex = Math.Clamp(_settings.FishReelKey, 0, 1);
        _fisher.ReelWithE = _fishReelKey.SelectedIndex == 1;
        _keepAwake.Checked = _settings.KeepAwake;
        _checkUpdates.Checked = _settings.CheckUpdates;
        _reportMinutes.Value = Math.Clamp(_settings.ReportMinutes / 15 * 15, 15, 240);
        _alertShot.Checked = _settings.AlertScreenshot;
        _reportOn.Checked = _settings.ReportOn;   // switched on for real in the Shown handler
        _rejoinOn.Checked = _settings.RejoinOn;   // same
        _trayOnMinimize.Checked = _settings.TrayOnMinimize;
        _fishCastKey.Items = new[] { "B", "E" };
        _fishCastKey.SelectedIndex = Math.Clamp(_settings.FishCastKey, 0, 1);
        _fisher.CastWithE = _fishCastKey.SelectedIndex == 1;

        _attackRate.Value = Math.Clamp(_settings.AttackClicksPerSecond, 1, 20);
        _clicker.ClicksPerSecond = (int)_attackRate.Value;

        _walkMode.Items = new[] { "Loop", "Back and forth" };
        _walkMode.SelectedIndex = Math.Clamp(_settings.WalkMode, 0, 1);
        _walkDwell.Value = Math.Clamp(_settings.WalkDwellSeconds, 0, 600);
        _walkHunt.Checked = _settings.WalkHunt;
        _walkAttack.Checked = _settings.WalkAttack;
        _smartHunt.Checked = _settings.WalkSmartHunt;
        _walker.Book = new MobBook(_settings.MobBook);
        _walker.XpGained = () => _xp.IsRunning ? _xp.Tracker.Get(DateTime.UtcNow).Gained : null;
        _walkStop.Value = Math.Clamp(_settings.WalkStopBarY, 450, 760);
        _walkAim.Value = Math.Clamp(_settings.WalkAimX, 1000, 1400);
        _walkReach.Value = Math.Clamp(_settings.WalkReachPx, 1, 20);
        _routes = RouteStore.Migrate(_settings.Routes, _settings.RoutePins, _settings.RouteOrder,
            _walkMode.SelectedIndex, (int)_walkDwell.Value, _walkHunt.Checked);
        _activeRoute = Math.Clamp(_settings.ActiveRoute, 0, _routes.Count - 1);
        _routeSlot.Items = _routes.Select(r => r.Name).ToArray();
        _routeSlot.SelectedIndex = _activeRoute;
        ShowRouteSlot(_activeRoute);

        for (int i = 0; i < _skillRows.Length; i++)
        {
            SkillSlot? saved = i < _settings.Skills.Count ? _settings.Skills[i] : null;
            _skillRows[i].Key.SetKey(saved != null && saved.Key != 0 ? (Keys)saved.Key : Keys.D1 + i);   // slot 1..6 start on keys 1..6
            _skillRows[i].Cooldown.Value = Math.Clamp(saved?.CooldownSeconds ?? 10, 1, 600);
            _skillRows[i].On.Checked = saved?.On ?? false;
        }
        PushSkills();

        _xpOn.Checked = _settings.XpCounterOn;   // switched on for real in the Shown handler

        _stuckMinutes.Value = Math.Clamp(_settings.StuckMinutes, 1, 60);
        _noXpOn.Checked = _settings.StuckNoXpOn;
        _noXpMinutes.Value = Math.Clamp(_settings.StuckNoXpMinutes, 2, 120);
        _watchdog.NoXpOn = _noXpOn.Checked;
        _watchdog.NoXpMinutes = (int)_noXpMinutes.Value;
        _watchdog.Xp = () => _xp.IsRunning ? _xp.Tracker.Get(DateTime.UtcNow) : null;
        _alertBeep.Checked = _settings.AlertBeep;
        _webhook.Inner.UseSystemPasswordChar = true;   // the address is a secret: don't show it on screen
        _webhook.Text = _settings.GetWebhook();
        _alerter.Beep = _alertBeep.Checked;
        _alerter.WebhookUrl = _webhook.Text.Trim();
        _pingId.Text = _settings.AlertPingUserId;
        _alerter.PingUserId = _pingId.Text.Trim();
        _watchdog.Minutes = (int)_stuckMinutes.Value;
        _stuckOn.Checked = _settings.StuckAlertOn;     // switched on for real in the Shown handler

        _saverLevel.Items = new[] { "Light", "Strong" };
        _saverLevel.SelectedIndex = Math.Clamp(_settings.SaverLevel, 0, 1);
        _saver.Level = (SaverLevel)_saverLevel.SelectedIndex;
        _saverOn.Checked = _settings.SaverOn;   // switched on for real in the Shown handler

        PopulateAccounts();
    }

    void WireEvents()
    {
        _launch.Click += async (_, _) => await LaunchAsync();
        _cancel.Click += (_, _) => _launchCts?.Cancel();
        _multi.CheckedChanged += (_, _) => ApplyMultiInstance();
        _protect.CheckedChanged += (_, _) => ApplyProtect();
        _timer.Tick += (_, _) => RefreshRunning();

        _afkOn.CheckedChanged += (_, _) => ApplyAfk();
        _afkMinutes.ValueChanged += (_, _) => _afk.Interval = TimeSpan.FromMinutes((double)_afkMinutes.Value);
        _afkAction.SelectedIndexChanged += (_, _) =>
        {
            _afk.Action = (AfkAction)Math.Max(0, _afkAction.SelectedIndex);
            _afkKeyField.Visible = _afk.Action == AfkAction.CustomKey;
        };
        _afkKey.KeyChanged += key => _afk.CustomKey = key;
        _afkTest.Click += async (_, _) => await _afk.TickAsync(force: true);
        _afkTimer.Tick += async (_, _) => await _afk.TickAsync();
        _afk.Log += SetStatus;

        _fishOn.CheckedChanged += (_, _) => ApplyFish();
        _fishCast.CheckedChanged += (_, _) => _fisher.AutoCast = _fishCast.Checked;
        _fishLead.ValueChanged += (_, _) => _fisher.LeadMs = (int)_fishLead.Value;
        _fishCastKey.SelectedIndexChanged += (_, _) => _fisher.CastWithE = _fishCastKey.SelectedIndex == 1;
        _fishReelKey.SelectedIndexChanged += (_, _) => _fisher.ReelWithE = _fishReelKey.SelectedIndex == 1;
        _keepAwake.CheckedChanged += (_, _) => UpdateKeepAwake();
        _fisher.Log += message =>
        {
            // Raised on the fisher's own thread, so hop over to the UI thread to touch the label.
            try { BeginInvoke(new Action(() => SetStatus(message))); } catch { /* window is closing */ }
        };

        _attackOn.CheckedChanged += (_, _) => ApplyAttack();
        _attackRate.ValueChanged += (_, _) => _clicker.ClicksPerSecond = (int)_attackRate.Value;
        foreach (SkillControls skill in _skillRows)
        {
            skill.On.CheckedChanged += (_, _) => PushSkills();
            skill.Key.KeyChanged += _ => PushSkills();
            skill.Cooldown.ValueChanged += (_, _) => PushSkills();
        }
        _clicker.Log += message =>
        {
            // Raised on the clicker's own thread, so hop over to the UI thread to touch the label.
            try { BeginInvoke(new Action(() => SetStatus(message))); } catch { /* window is closing */ }
        };

        _walkOn.CheckedChanged += (_, _) => ApplyWalk();
        _walkMode.SelectedIndexChanged += (_, _) => PushWalk();
        _walkDwell.ValueChanged += (_, _) => PushWalk();
        _walkHunt.CheckedChanged += (_, _) => PushWalk();
        _walkAttack.CheckedChanged += (_, _) => PushWalk();
        _smartHunt.CheckedChanged += (_, _) =>
        {
            PushWalk();
            if (_smartHunt.Checked && !_walkHunt.Checked) SetStatus("Smart hunting only matters while Hunt is on.");
        };
        _smartReset.Click += (_, _) =>
        {
            _walker.Book.Clear();
            _smartStats.Text = SmartHuntSummary();
            SetStatus("Smart hunting forgot what it learned and starts again.");
        };
        _walkStop.ValueChanged += (_, _) => PushWalk();
        _walkAim.ValueChanged += (_, _) => PushWalk();
        _walkReach.ValueChanged += (_, _) => PushWalk();
        _scanBtn.Click += async (_, _) => await ScanMarkersAsync(countdown: true);
        _orderBtn.Click += (_, _) =>
        {
            _route.AutoOrder(_route.LastScanPos ?? new PointF(0, 0));
            _routePanel.Invalidate();
            RefreshRouteInfo();
        };
        _clearOrderBtn.Click += (_, _) =>
        {
            _route.Route.Clear();
            _routePanel.Invalidate();
            RefreshRouteInfo();
        };
        _clearMarkersBtn.Click += (_, _) =>
        {
            if (_walkOn.Checked) _walkOn.Checked = false;
            _route.Pins.Clear();
            _route.Route.Clear();
            _route.ResetScan();
            _routePanel.Invalidate();
            RefreshRouteInfo();
            SetStatus("Route markers cleared.");
        };
        _routePanel.RouteChanged += RefreshRouteInfo;
        _routeStatsReset.Click += (_, _) =>
        {
            if (_activeRoute >= _routes.Count) return;
            _routes[_activeRoute].StatXp = 0;
            _routes[_activeRoute].StatSeconds = 0;
            SetStatus($"XP per hour of \"{_routes[_activeRoute].Name}\" starts again from zero.");
        };
        _routeSlot.SelectedIndexChanged += (_, _) => SwitchRouteSlot(_routeSlot.SelectedIndex);
        _routeName.Inner.TextChanged += (_, _) =>
        {
            if (_loadingRoute || _activeRoute >= _routes.Count) return;
            string name = _routeName.Text.Trim();
            if (name.Length > 18) name = name[..18];
            _routes[_activeRoute].Name = name.Length > 0 ? name : $"Route {_activeRoute + 1}";
            _routeSlot.Items = _routes.Select(r => r.Name).ToArray();
        };
        _walker.Log += message =>
        {
            try { BeginInvoke(new Action(() => SetStatus(message))); } catch { /* window is closing */ }
        };
        _walkTimer.Tick += (_, _) => RefreshWalkStatus();

        _xpOn.CheckedChanged += (_, _) => ApplyXp();
        _xpReset.Click += (_, _) =>
        {
            _xp.Tracker.Reset();
            RefreshXp();
            SetStatus("Session XP counter reset.");
        };
        _xpTimer.Tick += (_, _) => RefreshXp();

        _stuckOn.CheckedChanged += (_, _) => ApplyStuck();
        _stuckMinutes.ValueChanged += (_, _) => _watchdog.Minutes = (int)_stuckMinutes.Value;
        _noXpOn.CheckedChanged += (_, _) =>
        {
            _watchdog.NoXpOn = _noXpOn.Checked;
            if (_noXpOn.Checked && !_xpOn.Checked) SetStatus("The no-XP alert needs the XP counter (AFK page) switched on.");
        };
        _noXpMinutes.ValueChanged += (_, _) => _watchdog.NoXpMinutes = (int)_noXpMinutes.Value;
        _alertBeep.CheckedChanged += (_, _) => _alerter.Beep = _alertBeep.Checked;
        _webhook.Inner.TextChanged += (_, _) => _alerter.WebhookUrl = _webhook.Text.Trim();
        _pingId.Inner.TextChanged += (_, _) => _alerter.PingUserId = _pingId.Text.Trim();
        _watchdog.ResolveAccount = AccountNameForPid;
        _watchdog.Screenshot = pid => _alertShot.Checked ? GameShot.Capture(pid) : null;
        _reportOn.CheckedChanged += (_, _) => ApplyReport();
        _rejoinOn.CheckedChanged += (_, _) => ApplyRejoin();
        _rejoinTimer.Tick += async (_, _) => await RejoinTickAsync();
        _presenceTimer.Tick += async (_, _) => await RefreshPresenceAsync();
        _checkNow.Click += async (_, _) => await CheckForUpdateAsync(manual: true);
        _updateTimer.Tick += async (_, _) => { if (_checkUpdates.Checked) await CheckForUpdateAsync(manual: false); };
        _reportMinutes.ValueChanged += (_, _) =>
        {
            if (_reportOn.Checked) _nextReportUtc = _lastReportUtc.AddMinutes((double)_reportMinutes.Value);
        };
        _reportNow.Click += async (_, _) => await SendReportAsync(manual: true);
        _reportTimer.Tick += async (_, _) =>
        {
            if (!_reportOn.Checked || DateTime.UtcNow < _nextReportUtc) return;
            _nextReportUtc = DateTime.UtcNow.AddMinutes((double)_reportMinutes.Value);
            await SendReportAsync(manual: false);
        };
        _alertTest.Click += async (_, _) => await SendTestAlertAsync();
        _watchTimer.Tick += (_, _) => _watchdog.Tick();
        _watchdog.Log += SetStatus;

        _saverOn.CheckedChanged += (_, _) => ApplySaver();
        _saverLevel.SelectedIndexChanged += (_, _) =>
        {
            _saver.Level = (SaverLevel)Math.Max(0, _saverLevel.SelectedIndex);
            if (_saver.IsRunning)
            {
                _saver.Stop();    // put everything back to normal, then apply the new strength
                _saver.Start();
            }
        };
        _saverTimer.Tick += (_, _) => _saver.Tick();
        _saver.Log += SetStatus;

        // Saves a rotated cookie as soon as Roblox hands one out.
        RobloxApi.CookieRotated += _ => { try { _store.Save(); } catch { /* retried on next change */ } };

        Shown += (_, _) =>
        {
            ApplyMultiInstance();
            RefreshRunning();
            _timer.Start();
            if (_saverOn.Checked) ApplySaver();
            if (_stuckOn.Checked) ApplyStuck();
            _watchTimer.Start();
            if (_reportOn.Checked) ApplyReport();
            if (_rejoinOn.Checked) ApplyRejoin();
            _presenceTimer.Start();
            _ = RefreshPresenceAsync();
            _updateTimer.Start();
            if (_checkUpdates.Checked) _ = CheckForUpdateLaterAsync();
            if (_xpOn.Checked) _xp.Start();
            _xpTimer.Start();
            RefreshXp();
            _walkTimer.Start();
        };

        FormClosing += (_, _) =>
        {
            _launchCts?.Cancel();
            _timer.Stop();
            _afkTimer.Stop();
            _fisher.Stop();
            _walker.Stop();
            _walkTimer.Stop();
            _clicker.Stop();
            _xp.Stop();
            _xpTimer.Stop();
            _watchTimer.Stop();
            _reportTimer.Stop();
            _settings.ReportOn = _reportOn.Checked;
            _settings.ReportMinutes = (int)_reportMinutes.Value;
            _settings.AlertScreenshot = _alertShot.Checked;
            _saverTimer.Stop();
            _saver.Stop();   // gives every Roblox window its normal priority back
            KeepAwake.Set(false);
            _tray.Visible = false;   // otherwise the icon stays next to the clock until the mouse touches it
            _tray.Dispose();
            _settings.SaverOn = _saverOn.Checked;
            _settings.SaverLevel = Math.Max(0, _saverLevel.SelectedIndex);
            _settings.AfkMinutes = (int)_afkMinutes.Value;
            _settings.FishLeadMs = (int)_fishLead.Value;
            _settings.FishCastKey = Math.Max(0, _fishCastKey.SelectedIndex);
            _settings.FishReelKey = Math.Max(0, _fishReelKey.SelectedIndex);
            _settings.KeepAwake = _keepAwake.Checked;
            _settings.CheckUpdates = _checkUpdates.Checked;
            _settings.TrayOnMinimize = _trayOnMinimize.Checked;
            _settings.AttackClicksPerSecond = (int)_attackRate.Value;
            _settings.Skills = _skillRows
                .Select(r => new SkillSlot { On = r.On.Checked, Key = (int)r.Key.Key, CooldownSeconds = (int)r.Cooldown.Value })
                .ToList();
            _settings.WalkMode = Math.Max(0, _walkMode.SelectedIndex);
            _settings.WalkDwellSeconds = (int)_walkDwell.Value;
            _settings.WalkHunt = _walkHunt.Checked;
            _settings.WalkAttack = _walkAttack.Checked;
            _settings.WalkSmartHunt = _smartHunt.Checked;
            _settings.MobBook = _walker.Book.Export();
            _settings.WalkStopBarY = (int)_walkStop.Value;
            _settings.WalkAimX = (int)_walkAim.Value;
            _settings.WalkReachPx = (int)_walkReach.Value;
            KeepRouteSlot();
            _settings.Routes = _routes;
            _settings.ActiveRoute = _activeRoute;
            _settings.RoutePins = new();    // moved into Routes
            _settings.RouteOrder = new();
            _settings.XpCounterOn = _xpOn.Checked;
            _settings.StuckAlertOn = _stuckOn.Checked;
            _settings.StuckMinutes = (int)_stuckMinutes.Value;
            _settings.StuckNoXpOn = _noXpOn.Checked;
            _settings.StuckNoXpMinutes = (int)_noXpMinutes.Value;
            _settings.AlertBeep = _alertBeep.Checked;
            _settings.AlertPingUserId = _pingId.Text.Trim();
            _settings.SetWebhook(_webhook.Text.Trim());
            _settings.AfkAction = Math.Max(0, _afkAction.SelectedIndex);
            _settings.AfkKey = (int)_afkKey.Key;
            _settings.PlaceId = _place.Text.Trim();
            _settings.DelaySeconds = (int)_delay.Value;
            _settings.Save();
            _singleton.Dispose();
            _loginLock.Dispose();
        };
    }

    void SetStatus(string text) => _status.Text = text;

    void Warn(string text) =>
        MessageBox.Show(this, text, "FluxFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    // =================================================================== options

    void ApplyMultiInstance()
    {
        ApplyMultiInstanceCore();
        _multiPill.On = _singleton.IsHolding;
        _multiPill.Caption = _singleton.IsHolding ? "Multi-window on" : "Multi-window off";
    }

    void ApplyMultiInstanceCore()
    {
        if (_suppress) return;

        if (_multi.Checked)
        {
            if (_singleton.Acquire())
            {
                SetStatus("Multiple Roblox windows are allowed. Launch as many accounts as you like.");
                return;
            }

            string message = _singleton.LastError ?? "Couldn't enable multiple windows.";
            SetStatus(message);
            Warn(message);

            _suppress = true;
            _multi.Checked = false;
            _suppress = false;
        }
        else
        {
            _singleton.Release();
            SetStatus("Multiple windows are off: starting a new Roblox window will close the older one.");
        }
    }

    void ApplyProtect()
    {
        if (_suppress) return;

        if (_protect.Checked)
        {
            int locked = _loginLock.Acquire();
            if (locked > 0)
            {
                SetStatus("Roblox's shared login files are protected while this launcher is open.");
                return;
            }

            SetStatus("Couldn't lock Roblox's login files (a Roblox window may be open, or Roblox was never run). " +
                      "Close Roblox, then turn this on again.");
            _suppress = true;
            _protect.Checked = false;
            _suppress = false;
        }
        else
        {
            _loginLock.Release();
            SetStatus("Shared login protection is off.");
        }
    }

    void ApplyAfk()
    {
        if (_afkOn.Checked)
        {
            _afk.MarkAllDue();   // windows that are already open get their first key press soon
            _afkTimer.Start();
            SetStatus($"Anti-AFK is on: about every {(int)_afkMinutes.Value} min each Roblox window is briefly " +
                      "focused and gets a key press. It waits while you're using the PC. Keep the PC awake and unlocked.");
        }
        else
        {
            _afkTimer.Stop();
            SetStatus("Anti-AFK is off.");
        }
    }

    void ApplySaver()
    {
        if (_saverOn.Checked)
        {
            _saver.Level = (SaverLevel)Math.Max(0, _saverLevel.SelectedIndex);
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

    // =================================================================== auto-fish

    void ApplyFish()
    {
        if (_fishOn.Checked)
        {
            if (_walkOn.Checked) _walkOn.Checked = false;       // walking would pull you away from the water
            if (_attackOn.Checked) _attackOn.Checked = false;   // clicks would spoil the fishing minigame

            _fisher.AutoCast = _fishCast.Checked;
            _fisher.LeadMs = (int)_fishLead.Value;
            _fisher.CastWithE = _fishCastKey.SelectedIndex == 1;
            _fisher.ReelWithE = _fishReelKey.SelectedIndex == 1;
            _fisher.Start();

            SetStatus("Auto-fish is on. Click into the Roblox window you're fishing in: it ties itself to that window and " +
                      "ignores the others. F8 turns it off." +
                      (_fishCast.Checked
                          ? $" Auto-cast presses {(_fishCastKey.SelectedIndex == 1 ? "E" : "B")} whenever a prompt box like \"Cast\" is on screen, so only use it at your fishing spot."
                          : ""));
        }
        else
        {
            _fisher.Stop();
            SetStatus("Auto-fish is off.");
        }
    }

    // =================================================================== auto-walk

    /// <summary>Gives the walker the settings from the Walk page (it reads them again every tick).</summary>
    void PushWalk()
    {
        _walker.PingPong = _walkMode.SelectedIndex == 1;
        _walker.DwellSeconds = (double)_walkDwell.Value;
        _walker.Hunt = _walkHunt.Checked;
        _walker.AttackAtStops = _walkAttack.Checked;
        _walker.SmartHunt = _smartHunt.Checked;
        _walker.StopBarY = (float)_walkStop.Value;
        _walker.AimX = (float)_walkAim.Value;
        _walker.ReachPx = (float)_walkReach.Value;
    }

    void ApplyWalk()
    {
        if (_walkOn.Checked)
        {
            if (!_walkHunt.Checked && _route.Route.Count == 0)
            {
                _walkOn.Checked = false;   // comes back here with Checked = false, which does nothing
                SetStatus("Auto-walk needs a route (scan your markers and click them in order) or the Hunt switch.");
                return;
            }

            if (_fishOn.Checked) _fishOn.Checked = false;   // fishing doesn't walk
            PushWalk();
            _walker.Map = _route;
            _walker.Start();

            if (_walkAttack.Checked && !_attackOn.Checked)
            {
                _walkStartedAttack = true;
                _attackOn.Checked = true;
            }

            SetStatus("Auto-walk is on. Click into the Roblox window (Shift-Lock on). F6 turns it off.");
        }
        else
        {
            _walker.Stop();   // says "Auto-walk stopped" itself
            if (_walkStartedAttack)
            {
                _walkStartedAttack = false;
                _attackOn.Checked = false;
            }
        }
    }

    /// <summary>Copies what is on the Walk page (markers, order, walk settings) into the active route slot.</summary>
    void KeepRouteSlot()
    {
        if (_activeRoute < 0 || _activeRoute >= _routes.Count) return;
        SavedRoute slot = _routes[_activeRoute];
        RouteStore.Save(_route, slot);
        slot.Mode = Math.Max(0, _walkMode.SelectedIndex);
        slot.DwellSeconds = (int)_walkDwell.Value;
        slot.Hunt = _walkHunt.Checked;
    }

    /// <summary>Puts a route slot onto the Walk page.</summary>
    void ShowRouteSlot(int index)
    {
        _loadingRoute = true;
        try
        {
            SavedRoute slot = _routes[index];
            RouteMap loaded = RouteStore.Load(slot);
            _route.Pins.Clear();
            _route.Pins.AddRange(loaded.Pins);
            _route.Route.Clear();
            _route.Route.AddRange(loaded.Route);
            _route.SetScanPos(loaded.LastScanPos);
            _walkMode.SelectedIndex = Math.Clamp(slot.Mode, 0, 1);
            _walkDwell.Value = Math.Clamp(slot.DwellSeconds, 0, 600);
            _walkHunt.Checked = slot.Hunt;
            _routeName.Text = slot.Name;
        }
        finally
        {
            _loadingRoute = false;
        }
        PushWalk();
        _routePanel.Invalidate();
        RefreshRouteInfo();
    }

    void SwitchRouteSlot(int index)
    {
        if (_loadingRoute || index < 0 || index >= _routes.Count || index == _activeRoute) return;
        bool wasWalking = _walkOn.Checked;
        if (wasWalking) _walkOn.Checked = false;   // a different area: never keep walking the old route
        KeepRouteSlot();
        _activeRoute = index;
        ShowRouteSlot(index);
        SetStatus($"Route \"{_routes[index].Name}\" loaded." + (wasWalking ? " Auto-walk was stopped; press F6 to walk this route." : ""));
    }

    void RefreshRouteInfo()
    {
        _routeInfo.Text = _route.Pins.Count == 0
            ? "No markers yet."
            : $"{_route.Route.Count} of {_route.Pins.Count} markers in the route";
    }

    void RefreshWalkStatus()
    {
        // XP per hour for each route: XP counts for the route that Auto-walk is walking right now.
        DateTime nowUtc = DateTime.UtcNow;
        double seconds = (nowUtc - _lastStatsTick).TotalSeconds;
        _lastStatsTick = nowUtc;
        SavedRoute? active = _activeRoute < _routes.Count ? _routes[_activeRoute] : null;
        bool counting = _walker.IsRunning && _walker.PauseReason.Length == 0 && _xpOn.Checked;
        _routeStats.Tick(active, _xp.Tracker.Get(nowUtc).Gained, seconds, counting);
        _routeStatsText.Text = "XP per hour: " + string.Join("  \u00b7  ", _routes.Select(r =>
        {
            double perHour = RouteStatsMeter.PerHour(r);
            return perHour > 0 ? $"{r.Name} {perHour:N0} ({r.StatSeconds / 3600:0.0} h)" : $"{r.Name} not measured yet";
        }));
        string smart = SmartHuntSummary();
        if (_smartStats.Text != smart) _smartStats.Text = smart;

        if (!_walker.IsRunning)
        {
            _walkStatus.Text = "Off.";
            _walkStatus.ForeColor = Theme.Muted;
            return;
        }

        string pause = _walker.PauseReason;
        _walkStatus.Text = pause.Length > 0 ? "Waiting: " + pause : _walker.Status;
        _walkStatus.ForeColor = pause.Length > 0 ? Theme.Bad : Theme.Good;
    }

    async Task ScanMarkersAsync(bool countdown)
    {
        if (countdown)
        {
            _scanBtn.Enabled = false;
            for (int i = 4; i >= 1; i--)
            {
                SetStatus($"Click into your Roblox window now. Scanning the minimap in {i}...");
                await Task.Delay(1000);
            }
        }

        SetStatus("Scanning the minimap...");
        string error = "";
        List<PointF>? offsets = await Task.Run(() => AutoWalker.CaptureMarkers(out error));
        if (offsets == null)
        {
            SetStatus(error);
        }
        else
        {
            RouteMap.ScanResult result = _route.AddScan(offsets, _route.LastScanPos, out int added);
            SetStatus(result switch
            {
                RouteMap.ScanResult.NothingSeen => "No map markers are visible on the minimap here. Walk closer to your markers and try again.",
                RouteMap.ScanResult.CannotLink => "These markers don't match the ones already scanned. Stand where at least 2 of the earlier markers are still on the minimap and scan again (or clear the markers to start over).",
                RouteMap.ScanResult.Started => $"Map started with {added} marker(s). Walk a bit and scan again to add more, or click the dots in walking order.",
                _ => added == 0 ? "Scan linked: no new markers here." : $"Scan linked: {added} new marker(s), {_route.Pins.Count} in total."
            });
        }
        _routePanel.Invalidate();
        RefreshRouteInfo();
        _scanBtn.Enabled = true;
    }

    // =================================================================== auto-attack and stuck alert

    void ApplyAttack()
    {
        if (_attackOn.Checked)
        {
            if (_fishOn.Checked) _fishOn.Checked = false;   // clicks would spoil the fishing minigame

            _clicker.ClicksPerSecond = (int)_attackRate.Value;
            PushSkills();
            _clicker.Start();

            int skillCount = _skillRows.Count(r => r.On.Checked);
            SetStatus("Auto-attack is on" + (skillCount > 0 ? $" with {skillCount} skill(s)" : "") +
                      ". It acts while a Roblox window is in front and your mouse pointer is inside it. F7 turns it off.");
        }
        else
        {
            _clicker.Stop();   // says "Auto-attack stopped" itself
        }
    }

    /// <summary>Gives Auto-attack the skills that are switched on (key + cooldown).</summary>
    void PushSkills()
    {
        _clicker.SetSkills(_skillRows
            .Where(r => r.On.Checked && r.Key.Key != Keys.None)
            .Select(r => (r.Key.Key, (int)r.Cooldown.Value)));
    }

    void ApplyXp()
    {
        if (_xpOn.Checked) _xp.Start();
        else _xp.Stop();

        RefreshXp();
    }

    /// <summary>Updates the Session XP card (called once a second).</summary>
    void RefreshXp()
    {
        XpTracker.Snapshot s = _xp.Tracker.Get(DateTime.UtcNow);
        _xpTotal.Text = $"+{s.Gained:N0} XP";

        if (!_xpOn.Checked)
        {
            _xpDetails.Text = "Switched off.";
            return;
        }

        if (!s.HasReading)
        {
            _xpDetails.Text = _xp.Status;
            return;
        }

        string rate = s.RecentPerHour > 0 ? $"{s.RecentPerHour:N0} XP/h now (last 10 min)" : "XP/h shows after 1 minute";
        string average = s.PerHour > 0 ? $"{s.PerHour:N0} XP/h average" : "";
        string levels = s.LevelUps == 1 ? "1 level-up" : $"{s.LevelUps} level-ups";
        string time = $"{(int)s.Elapsed.TotalHours}:{s.Elapsed.Minutes:00}:{s.Elapsed.Seconds:00}";
        string next = s.NextLevelIn is TimeSpan t ? $"next level in {FormatDuration(t)}" : "next level: no recent XP";
        _xpDetails.Text = $"{time}  \u00b7  {rate}" + (average.Length > 0 ? $"  \u00b7  {average}" : "") + $"  \u00b7  {levels}\r\n" +
                          $"EXP {s.Current:N0} / {s.Max:N0}  \u00b7  {next}  \u00b7  {_xp.Status}";
    }

    /// <summary>"45 min", "6 h 20 min", "more than 99 h".</summary>
    static string FormatDuration(TimeSpan t)
    {
        if (t.TotalHours >= 99) return "more than 99 h";
        if (t.TotalMinutes < 1) return "less than a minute";
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(int)t.TotalMinutes} min";
    }

    void ApplyStuck()
    {
        _watchdog.Enabled = _stuckOn.Checked;
        _watchdog.Minutes = (int)_stuckMinutes.Value;

        SetStatus(_stuckOn.Checked
            ? $"Stuck alert is on: you'll be alerted if Auto-fish or Auto-attack does nothing for {(int)_stuckMinutes.Value} min" +
              (!_noXpOn.Checked ? "." : _xpOn.Checked ? $", or no XP comes in for {(int)_noXpMinutes.Value} min."
                  : ". Turn on the XP counter (AFK page) to be warned when no XP comes in too.")
            : "Stuck alert is off.");
    }

    async Task SendTestAlertAsync()
    {
        _alerter.WebhookUrl = _webhook.Text.Trim();
        _alerter.PingUserId = _pingId.Text.Trim();
        _alerter.Beep = _alertBeep.Checked;

        _alertTest.Enabled = false;
        try
        {
            string result = await _alerter.SendAsync($"FluxFlow test alert ({DateTime.Now:HH:mm}). If you can read this, alerts work.");
            SetStatus("Test alert: " + result + ".");
        }
        finally
        {
            _alertTest.Enabled = true;
        }
    }

    // F8 toggles auto-fish, F7 auto-attack and F6 auto-walk from anywhere, including while the game has focus.
    // F10 scans the minimap markers for the walking route. F9 saves a debug snapshot.
    const int WmHotkey = 0x0312;
    const int FishHotkeyId = 0x4D52;   // arbitrary id
    const int DebugHotkeyId = 0x4D53;
    const int AttackHotkeyId = 0x4D54;
    const int WalkHotkeyId = 0x4D55;
    const int ScanHotkeyId = 0x4D56;
    const uint ModNoRepeat = 0x4000;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(this);

        if (!RegisterHotKey(Handle, FishHotkeyId, ModNoRepeat, (uint)Keys.F8))
            SetStatus("F8 is already used by another app, so the Auto-fish hotkey isn't available. The switch still works.");
        RegisterHotKey(Handle, DebugHotkeyId, ModNoRepeat, (uint)Keys.F9);
        if (!RegisterHotKey(Handle, AttackHotkeyId, ModNoRepeat, (uint)Keys.F7))
            SetStatus("F7 is already used by another app, so the Auto-attack hotkey isn't available. The switch still works.");
        RegisterHotKey(Handle, WalkHotkeyId, ModNoRepeat, (uint)Keys.F6);
        RegisterHotKey(Handle, ScanHotkeyId, ModNoRepeat, (uint)Keys.F10);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, FishHotkeyId);
        UnregisterHotKey(Handle, DebugHotkeyId);
        UnregisterHotKey(Handle, AttackHotkeyId);
        UnregisterHotKey(Handle, WalkHotkeyId);
        UnregisterHotKey(Handle, ScanHotkeyId);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == FishHotkeyId)
        {
            _fishOn.Checked = !_fishOn.Checked;
            return;
        }
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == AttackHotkeyId)
        {
            _attackOn.Checked = !_attackOn.Checked;
            return;
        }
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == WalkHotkeyId)
        {
            _walkOn.Checked = !_walkOn.Checked;
            return;
        }
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == ScanHotkeyId)
        {
            _ = ScanMarkersAsync(countdown: false);
            return;
        }
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == DebugHotkeyId)
        {
            _ = SaveDebugSnapshotAsync();
            return;
        }
        base.WndProc(ref m);
    }

    async Task SaveDebugSnapshotAsync()
    {
        SetStatus("Saving a debug snapshot of the focused Roblox window...");
        string message = await Task.Run(() =>
        {
            string text = AutoFisher.SaveDebugSnapshot();
            string walk = AutoWalker.SaveDebug();
            return walk.Length > 0 ? text + " " + walk : text;
        });
        SetStatus(message);
    }

    // =================================================================== accounts

    void PopulateAccounts()
    {
        // Keep the ticks when the list is rebuilt (after adding or removing an account).
        var ticked = _accountList.Rows.OfType<AccountRow>().Where(r => r.Checked).Select(r => r.Account.UserId).ToHashSet();

        var rows = new List<Control>();
        foreach (Account account in _store.Accounts)
        {
            var row = new AccountRow(account) { Checked = ticked.Contains(account.UserId) };
            if (_presence.Get(account.UserId) is PresenceInfo seen) row.SetPresence(seen.Type);
            row.CheckedChanged += (_, _) => UpdateLaunchButton();
            row.RemoveClicked += (_, _) => RemoveAccount(account);
            rows.Add(row);
        }

        _accountList.SetRows(rows);
        UpdateLaunchButton();
    }

    void UpdateLaunchButton()
    {
        int n = _accountList.Rows.OfType<AccountRow>().Count(r => r.Checked);
        _launch.Text = n == 0 ? "Launch" : n == 1 ? "Launch 1 account" : $"Launch {n} accounts";
    }

    async Task AddAccountAsync()
    {
        using var login = new LoginForm();
        if (login.ShowDialog(this) != DialogResult.OK || login.Cookie == null) return;

        SetStatus("Checking the new login...");
        try
        {
            var account = new Account { Cookie = login.Cookie };
            var user = await RobloxApi.GetUserAsync(account);
            if (user == null)
            {
                Warn("Roblox didn't accept that login. Please try adding the account again.");
                return;
            }

            account.UserId = user.Id;
            account.Username = user.Name;
            account.DisplayName = user.DisplayName;
            _store.Upsert(account);

            PopulateAccounts();
            SetStatus($"Added {user.Name}.");
        }
        catch (Exception ex)
        {
            SetStatus("Couldn't add the account: " + ex.Message);
        }
    }

    void RemoveAccount(Account account)
    {
        var answer = MessageBox.Show(this,
            $"Remove {account.Username} from this launcher?\n(This only forgets the saved login here.)",
            "FluxFlow", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        _store.Remove(account);
        PopulateAccounts();
        SetStatus($"Removed {account.Username}.");
    }

    async Task CheckLoginsAsync()
    {
        _checkBtn.Enabled = false;
        int expired = 0;

        try
        {
            foreach (AccountRow row in _accountList.Rows.OfType<AccountRow>().ToList())
            {
                if (row.IsDisposed) continue;

                Account account = row.Account;
                row.SetStatus("Checking...", RowStatus.Neutral);

                try
                {
                    var user = await RobloxApi.GetUserAsync(account);
                    if (row.IsDisposed) continue;   // the list was rebuilt while we were waiting

                    if (user != null)
                    {
                        account.Username = user.Name;
                        account.DisplayName = user.DisplayName;
                        row.SetStatus("Logged in", RowStatus.Good);
                    }
                    else
                    {
                        expired++;
                        row.SetStatus("Login expired", RowStatus.Bad);
                    }
                }
                catch (Exception ex)
                {
                    if (!row.IsDisposed) row.SetStatus("Error", RowStatus.Bad);
                    SetStatus($"Couldn't check {account.Username}: {ex.Message}");
                }

                await Task.Delay(600);   // be gentle with Roblox
            }

            _store.Save();
            SetStatus(expired > 0
                ? $"{expired} login(s) expired. Remove those accounts and add them again."
                : "Finished checking logins.");
        }
        finally
        {
            _checkBtn.Enabled = true;
        }
    }

    // =================================================================== launching

    async Task LaunchAsync()
    {
        bool havePlaceBox = RobloxApi.TryParsePlaceId(_place.Text, out long boxPlace);

        string? job = string.IsNullOrWhiteSpace(_job.Text) ? null : _job.Text.Trim();
        if (job != null && !Guid.TryParse(job, out _))
        {
            Warn("The server (job) ID must be a GUID like 01af84de-4bca-413c-8361-ec23bfda85b2, or leave it empty.");
            return;
        }

        // Private server link (optional). It is only read here; nothing is sent to Roblox yet.
        PrivateServerTarget? priv = null;
        if (!string.IsNullOrWhiteSpace(_private.Text))
        {
            if (job != null)
            {
                Warn("Use either a private server link or a public server (job) ID, not both.");
                return;
            }

            if (!PrivateServerLink.TryParse(_private.Text, out priv, out string? parseError))
            {
                Warn(parseError ?? "Couldn't read that private server link.");
                return;
            }

            if (priv.ShareCode == null && priv.PlaceId == null && !havePlaceBox)
            {
                Warn("That private server code doesn't say which game it belongs to. Enter the game's Place ID as well.");
                return;
            }
        }
        else if (!havePlaceBox)
        {
            Warn("Enter a Place ID (digits) or paste a roblox.com/games/... link.");
            return;
        }

        string? note = null;

        var chosen = _accountList.Rows.OfType<AccountRow>().Where(r => r.Checked).Select(r => r.Account).ToList();
        if (chosen.Count == 0)
        {
            Warn("Tick at least one account to launch.");
            return;
        }

        if (chosen.Count > 1 && !_multi.Checked)
        {
            Warn("Turn on \"Allow multiple Roblox windows\" first (on the Windows page, with all Roblox windows closed).");
            return;
        }

        _settings.PlaceId = _place.Text.Trim();
        _settings.DelaySeconds = (int)_delay.Value;
        _settings.Save();

        _launchCts = new CancellationTokenSource();
        var ct = _launchCts.Token;
        int delay = (int)_delay.Value;
        SetLaunching(true);

        try
        {
            for (int i = 0; i < chosen.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var account = chosen[i];
                string prefix = $"[{i + 1}/{chosen.Count}] {account.Username}";

                var beforeList = RobloxApi.GetInstances();
                int before = beforeList.Count;
                var beforePids = beforeList.Select(x => x.Pid).ToHashSet();

                LaunchTarget target;
                if (priv == null)
                {
                    target = new LaunchTarget(boxPlace, job);
                }
                else if (priv.ShareCode != null)
                {
                    // New-style share link: each account opens it with its own login.
                    SetStatus($"{prefix}: opening the private server link...");
                    var resolved = await RobloxApi.ResolvePrivateShareLinkAsync(account, priv.ShareCode, ct);
                    if (!resolved.IsValid)
                        note = $"Roblox reports that private server link as \"{resolved.Status}\", so joining may fail.";
                    target = new LaunchTarget(resolved.PlaceId, LinkCode: resolved.LinkCode);
                }
                else
                {
                    target = new LaunchTarget(priv.PlaceId ?? boxPlace, LinkCode: priv.LinkCode, AccessCode: priv.AccessCode);
                }

                // The ticket is fetched last, right before launching, because it is short-lived.
                SetStatus($"{prefix}: getting a launch ticket...");
                string ticket = await RobloxApi.GetAuthTicketAsync(account, ct);

                SetStatus($"{prefix}: starting Roblox...");
                RobloxApi.Launch(ticket, target);
                _ = TrackNewWindowAsync(account, target, beforePids);   // remember which window is this account's

                if (i < chosen.Count - 1)
                {
                    SetStatus($"{prefix}: waiting for the window, then pausing {delay}s...");
                    await WaitForNewInstanceAsync(before, TimeSpan.FromSeconds(45), ct);
                    await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                }
            }

            SetStatus("All launches sent. Roblox may take a moment to open each window." +
                      (note != null ? " " + note : ""));
        }
        catch (OperationCanceledException)
        {
            SetStatus("Launch cancelled.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            SetStatus("Couldn't start Roblox.");
            Warn("Windows couldn't open Roblox. Is Roblox installed? Try launching any game from roblox.com once.");
        }
        catch (Exception ex)
        {
            SetStatus("Launch failed: " + ex.Message);
            Warn(ex.Message);
        }
        finally
        {
            SetLaunching(false);
            RefreshRunning();
        }
    }

    void SetLaunching(bool on)
    {
        _launch.Enabled = !on;
        _cancel.Enabled = on;
    }

    /// <summary>
    /// After launching an account, notice which new Roblox window appeared and remember it belongs to that account,
    /// so the stuck alert can say whose window it is. Windows opened outside this launcher stay unnamed.
    /// </summary>
    async Task TrackNewWindowAsync(Account account, LaunchTarget target, HashSet<int> pidsBefore)
    {
        string username = account.Username;
        // Auto-rejoin starts this account the same way again (a public server ID is left out: that server may be gone).
        _rejoinPlans[account.UserId] = (account, target with { JobId = null });
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(1000);

            var fresh = RobloxApi.GetInstances()
                .Where(x => !pidsBefore.Contains(x.Pid) && !_pidAccounts.ContainsKey(x.Pid))
                .OrderBy(x => x.Started ?? DateTime.MaxValue)
                .ToList();

            if (fresh.Count > 0)
            {
                _pidAccounts[fresh[0].Pid] = (username, fresh[0].Started);
                // the window's real start time: its Roblox log file is made right then
                _rejoin.Track(fresh[0].Pid, account.UserId, username, fresh[0].Started?.ToUniversalTime() ?? DateTime.UtcNow);
                return;
            }
        }
    }

    string? AccountNameForPid(int pid)
    {
        if (pid == 0 || !_pidAccounts.TryGetValue(pid, out var entry)) return null;

        try
        {
            using var process = Process.GetProcessById(pid);
            // The same number can be handed to a different program later; only trust it if it is the same window.
            if (entry.Started != null && Math.Abs((process.StartTime - entry.Started.Value).TotalSeconds) > 2)
                return null;
        }
        catch
        {
            // The window is gone (that is exactly when we want the name for the alert), so the saved name stands.
        }

        return entry.Name;
    }

    static async Task WaitForNewInstanceAsync(int before, TimeSpan timeout, CancellationToken ct)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            if (RobloxApi.GetInstances().Count > before) return;
            await Task.Delay(1000, ct);
        }
    }

    // =================================================================== running windows

    void RefreshRunning()
    {
        var list = RobloxApi.GetInstances().OrderBy(x => x.Started ?? DateTime.MaxValue).ToList();
        var pids = list.Select(x => x.Pid).ToList();

        // Only rebuild the rows when the set of windows actually changed (avoids flicker every 2 seconds).
        if (!pids.SequenceEqual(_shownPids))
        {
            _shownPids = pids;

            var rows = new List<Control>();
            foreach (var (pid, started) in list)
            {
                var row = new WindowRow(pid, started);
                row.CloseClicked += async (_, _) => await CloseInstancesAsync(new List<int> { pid });
                rows.Add(row);
            }
            _runningList.SetRows(rows);
        }

        _nav[1].Badge = list.Count > 0 ? list.Count.ToString() : "";
        _runningSubtitle.Text = list.Count == 0 ? "No Roblox windows are running"
            : list.Count == 1 ? "1 Roblox window running"
            : $"{list.Count} Roblox windows running";

        UpdateKeepAwake();
        UpdateTrayText();
    }

    /// <summary>Asks Windows to stay awake while any tool is on (and stops asking when none is).</summary>
    void UpdateKeepAwake() =>
        KeepAwake.Set(_keepAwake.Checked && (_afkOn.Checked || _fishOn.Checked || _attackOn.Checked || _walkOn.Checked || _rejoinOn.Checked));

    async Task CloseInstancesAsync(List<int> pids)
    {
        if (pids.Count == 0) return;
        foreach (int pid in pids) _rejoin.ClosedOnPurpose(pid);   // closed on purpose: auto-rejoin leaves it closed
        await Task.WhenAll(pids.Select(pid => Task.Run(() => RobloxApi.Close(pid))));
        RefreshRunning();
    }

    async Task CloseAllAsync()
    {
        var all = RobloxApi.GetInstances().Select(x => x.Pid).ToList();
        if (all.Count == 0) return;

        var answer = MessageBox.Show(this,
            $"Close {all.Count} Roblox window(s)? Unsaved progress in those games will be lost.",
            "FluxFlow", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes) await CloseInstancesAsync(all);
    }
}
