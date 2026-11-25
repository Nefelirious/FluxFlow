using System.Drawing.Drawing2D;

namespace FluxFlow;

/// <summary>One entry in the left sidebar.</summary>
sealed class NavItem : ThemedControl
{
    bool _hover;
    bool _selected;
    string _badge = "";

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    /// <summary>A small count shown on the right (empty = nothing).</summary>
    public string Badge
    {
        get => _badge;
        set
        {
            if (_badge == value) return;
            _badge = value;
            Invalidate();
        }
    }

    public NavItem()
    {
        BackColor = Theme.Sidebar;
        Cursor = Cursors.Hand;
        Height = Theme.S(40);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Sidebar);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var body = new RectangleF(0, 0, Width, Height);
        if (_selected) Theme.FillRound(g, Theme.Raised, body, Theme.S(8));
        else if (_hover) Theme.FillRound(g, Theme.Hover, body, Theme.S(8));

        if (_selected)
        {
            // purple marker on the left edge
            Theme.FillRound(g, Theme.Accent,
                new RectangleF(Theme.S(5), Theme.S(10), Theme.S(3), Height - Theme.S(20)), Theme.S(2));
        }

        int textLeft = Theme.S(20);
        int badgeWidth = 0;

        if (_badge.Length > 0)
        {
            badgeWidth = Math.Max(Theme.S(24), Theme.Measure(_badge, Theme.Small).Width + Theme.S(14));
            var pill = new Rectangle(Width - badgeWidth - Theme.S(10), (Height - Theme.S(20)) / 2, badgeWidth, Theme.S(20));
            Theme.FillRound(g, _selected ? Theme.Accent : Theme.Raised, pill, Theme.S(10));
            Theme.DrawText(g, _badge, Theme.Small, pill, _selected ? Theme.OnAccent : Theme.Text, TextFormatFlags.HorizontalCenter);
            badgeWidth += Theme.S(10);
        }

        Color color = _selected ? Theme.TextStrong : _hover ? Theme.Text : Theme.Muted;
        Theme.DrawText(g, Text, _selected ? Theme.Strong : Theme.Body,
            new Rectangle(textLeft, 0, Width - textLeft - badgeWidth - Theme.S(6), Height), color);
    }
}

/// <summary>A small dot plus a caption, used at the bottom of the sidebar.</summary>
sealed class StatusPill : ThemedControl
{
    bool _on;
    string _caption = "";

    public bool On
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Invalidate();
        }
    }

    public string Caption
    {
        get => _caption;
        set
        {
            if (_caption == value) return;
            _caption = value;
            Invalidate();
        }
    }

    public StatusPill()
    {
        BackColor = Theme.Sidebar;
        Height = Theme.S(34);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Sidebar);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int d = Theme.S(8);
        using (var brush = new SolidBrush(_on ? Theme.Dot : Theme.Faint))
            g.FillEllipse(brush, Theme.S(14), (Height - d) / 2, d, d);

        Theme.DrawText(g, _caption, Theme.Small,
            new Rectangle(Theme.S(30), 0, Math.Max(0, Width - Theme.S(34)), Height), Theme.Muted);
    }
}

/// <summary>A vertical list of fixed-height rows that scrolls when there are many.</summary>
sealed class RowList : Panel
{
    readonly List<Control> _rows = new();
    string _emptyText = "";

    public int RowHeight { get; set; } = Theme.S(54);

    public IReadOnlyList<Control> Rows => _rows;

    /// <summary>Shown in the middle when the list has no rows.</summary>
    public string EmptyText
    {
        get => _emptyText;
        set
        {
            _emptyText = value;
            Invalidate();
        }
    }

    public RowList()
    {
        AutoScroll = true;
        BackColor = Theme.Window;
        DoubleBuffered = true;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkScrollbars(this);
    }

    /// <summary>Replaces all rows. The old rows are disposed.</summary>
    public void SetRows(IEnumerable<Control> rows)
    {
        SuspendLayout();

        foreach (Control old in _rows)
        {
            Controls.Remove(old);
            old.Dispose();
        }
        _rows.Clear();

        _rows.AddRange(rows);
        foreach (Control row in _rows) Controls.Add(row);

        ResumeLayout(false);
        Relayout();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        Relayout();
    }

    bool _layingOut;

    void Relayout()
    {
        if (_layingOut) return;
        _layingOut = true;

        try
        {
            // Two passes: the first may make a vertical scroll bar appear, which narrows the client area,
            // so the rows are laid out again at the new width (otherwise a sideways scroll bar would show up).
            for (int pass = 0; pass < 2; pass++)
            {
                int y = 0;
                int width = ClientSize.Width;

                foreach (Control row in _rows)
                {
                    row.SetBounds(0, y, width, RowHeight);
                    y += RowHeight;
                }

                AutoScrollMinSize = new Size(0, y);
                if (ClientSize.Width == width) break;
            }
        }
        finally
        {
            _layingOut = false;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        if (_rows.Count == 0 && _emptyText.Length > 0)
        {
            Theme.DrawText(e.Graphics, _emptyText, Theme.Body, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter);
        }
    }
}

enum RowStatus
{
    Neutral,
    Good,
    Bad
}

/// <summary>One saved Roblox account: checkbox, avatar, names, login status and a Remove button.</summary>
sealed class AccountRow : ThemedControl
{
    bool _checked;
    bool _hover;
    bool _hoverRemove;
    string _statusText = "Not checked";
    RowStatus _status = RowStatus.Neutral;
    int _presence = Presence.Unknown;

    public Account Account { get; }

    public event EventHandler? CheckedChanged;
    public event EventHandler? RemoveClicked;

    public AccountRow(Account account)
    {
        Account = account;
        Cursor = Cursors.Hand;
        Height = Theme.S(54);
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>What Roblox says about this account (dot on the avatar and a word after the display name).</summary>
    public void SetPresence(int type)
    {
        if (type == _presence) return;
        _presence = type;
        Invalidate();
    }

    public void SetStatus(string text, RowStatus status)
    {
        _statusText = text;
        _status = status;
        Invalidate();
    }

    Rectangle CheckBoxRect => new(Theme.S(18), (Height - Theme.S(18)) / 2, Theme.S(18), Theme.S(18));
    Rectangle AvatarRect => new(Theme.S(52), (Height - Theme.S(34)) / 2, Theme.S(34), Theme.S(34));
    Rectangle RemoveRect => new(Width - Theme.S(16) - Theme.S(72), (Height - Theme.S(28)) / 2, Theme.S(72), Theme.S(28));

    Rectangle ChipRect
    {
        get
        {
            int width = Theme.Measure(_statusText, Theme.Small).Width + Theme.S(24);
            return new Rectangle(RemoveRect.Left - Theme.S(12) - width, (Height - Theme.S(24)) / 2, width, Theme.S(24));
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _hoverRemove = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool over = RemoveRect.Contains(e.Location);
        if (over != _hoverRemove)
        {
            _hoverRemove = over;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (RemoveRect.Contains(e.Location))
            {
                // Deferred: the handler rebuilds the list, which disposes this row.
                BeginInvoke(new Action(() => RemoveClicked?.Invoke(this, EventArgs.Empty)));
            }
            else
            {
                Checked = !Checked;
            }
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_hover ? Theme.Hover : Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var line = new Pen(Theme.Hairline))
            g.DrawLine(line, 0, Height - 1, Width, Height - 1);

        // ---- checkbox
        Rectangle box = CheckBoxRect;
        if (_checked)
        {
            Theme.FillRound(g, Theme.Accent, box, Theme.S(4));
            using var tick = new Pen(Theme.OnAccent, Math.Max(1.6f, Theme.S(2)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            g.DrawLines(tick, new[]
            {
                new PointF(box.X + box.Width * 0.26f, box.Y + box.Height * 0.54f),
                new PointF(box.X + box.Width * 0.43f, box.Y + box.Height * 0.72f),
                new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.30f)
            });
        }
        else
        {
            Theme.StrokeRound(g, Theme.Faint,
                new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), Theme.S(4), 1.5f);
        }

        // ---- avatar with the first letter of the username
        Rectangle avatar = AvatarRect;
        using (var brush = new SolidBrush(Theme.Raised))
            g.FillEllipse(brush, avatar);
        string initial = Account.Username.Length > 0 ? Account.Username.Substring(0, 1).ToUpperInvariant() : "?";
        Theme.DrawText(g, initial, Theme.Strong, avatar, Theme.Text, TextFormatFlags.HorizontalCenter);
        Color? dot = _presence switch
        {
            Presence.InGame => Theme.Dot,
            Presence.Online => Color.FromArgb(0x5B, 0x9B, 0xF0),
            Presence.Offline => Theme.Faint,
            Presence.InStudio => Color.FromArgb(0xF0, 0xA9, 0x4C),
            _ => null
        };
        if (dot is Color dotColor)
        {
            int d = Theme.S(11);
            var dotRect = new Rectangle(avatar.Right - d + Theme.S(1), avatar.Bottom - d + Theme.S(1), d, d);
            using var ring = new SolidBrush(_hover ? Theme.Hover : Theme.Window);
            g.FillEllipse(ring, Rectangle.Inflate(dotRect, Theme.S(2), Theme.S(2)));
            using var fill = new SolidBrush(dotColor);
            g.FillEllipse(fill, dotRect);
        }

        // ---- login status chip
        Rectangle chip = ChipRect;
        Color chipBack = _status == RowStatus.Good ? Theme.GoodBack : _status == RowStatus.Bad ? Theme.BadBack : Theme.Raised;
        Color chipText = _status == RowStatus.Good ? Theme.Good : _status == RowStatus.Bad ? Theme.Bad : Theme.Muted;
        Theme.FillRound(g, chipBack, chip, chip.Height / 2f);
        Theme.DrawText(g, _statusText, Theme.Small, chip, chipText, TextFormatFlags.HorizontalCenter);

        // ---- names
        int nameLeft = avatar.Right + Theme.S(12);
        int nameWidth = Math.Max(Theme.S(20), chip.Left - nameLeft - Theme.S(12));
        Theme.DrawText(g, Account.Username, Theme.Strong, new Rectangle(nameLeft, Theme.S(9), nameWidth, Theme.S(18)), Theme.TextStrong);
        string second = string.Join("  \u00b7  ", new[] { Account.DisplayName, Presence.Label(_presence) }.Where(x => x.Length > 0));
        if (second.Length > 0)
            Theme.DrawText(g, second, Theme.Small, new Rectangle(nameLeft, Theme.S(28), nameWidth, Theme.S(16)), Theme.Muted);

        // ---- remove button (only while hovering the row)
        if (_hover)
        {
            Rectangle remove = RemoveRect;
            if (_hoverRemove) Theme.FillRound(g, Theme.BadBack, remove, Theme.S(6));
            Theme.DrawText(g, "Remove", Theme.Small, remove, _hoverRemove ? Theme.Bad : Theme.Muted, TextFormatFlags.HorizontalCenter);
        }
    }
}

/// <summary>One running Roblox window: process id, start time and a Close button.</summary>
sealed class WindowRow : ThemedControl
{
    bool _hover;
    bool _hoverClose;
    readonly string _started;

    public int Pid { get; }

    public event EventHandler? CloseClicked;

    public WindowRow(int pid, DateTime? started)
    {
        Pid = pid;
        _started = started?.ToString("HH:mm:ss") ?? "unknown";
        Height = Theme.S(54);
    }

    Rectangle CloseRect => new(Width - Theme.S(16) - Theme.S(72), (Height - Theme.S(28)) / 2, Theme.S(72), Theme.S(28));

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _hoverClose = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool over = CloseRect.Contains(e.Location);
        if (over != _hoverClose)
        {
            _hoverClose = over;
            Cursor = over ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && CloseRect.Contains(e.Location))
            BeginInvoke(new Action(() => CloseClicked?.Invoke(this, EventArgs.Empty)));

        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_hover ? Theme.Hover : Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var line = new Pen(Theme.Hairline))
            g.DrawLine(line, 0, Height - 1, Width, Height - 1);

        int d = Theme.S(8);
        using (var brush = new SolidBrush(Theme.Dot))
            g.FillEllipse(brush, Theme.S(20), (Height - d) / 2, d, d);

        int left = Theme.S(42);
        int width = Math.Max(Theme.S(20), CloseRect.Left - left - Theme.S(12));
        Theme.DrawText(g, "Roblox window", Theme.Strong, new Rectangle(left, Theme.S(9), width, Theme.S(18)), Theme.TextStrong);
        Theme.DrawText(g, $"Process {Pid} - started {_started}", Theme.Small,
            new Rectangle(left, Theme.S(28), width, Theme.S(16)), Theme.Muted);

        Rectangle close = CloseRect;
        var rect = new RectangleF(close.X + 0.5f, close.Y + 0.5f, close.Width - 1, close.Height - 1);
        if (_hoverClose) Theme.FillRound(g, Theme.BadBack, rect, Theme.S(6));
        Theme.StrokeRound(g, _hoverClose ? Theme.Bad : Theme.Border, rect, Theme.S(6));
        Theme.DrawText(g, "Close", Theme.Small, close, _hoverClose ? Theme.Bad : Theme.Text, TextFormatFlags.HorizontalCenter);
    }
}
