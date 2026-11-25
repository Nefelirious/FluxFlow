using System.Drawing.Drawing2D;

namespace FluxFlow;

/// <summary>Base for the small hand-drawn controls: opaque, double-buffered, never takes keyboard focus.</summary>
abstract class ThemedControl : Control
{
    protected ThemedControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);

        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = Theme.Body;
    }
}

/// <summary>A container with a thin rounded border.</summary>
sealed class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        BackColor = Theme.Window;
        Padding = new Padding(Theme.S(16));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.StrokeRound(e.Graphics, Theme.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Theme.S(10));
    }
}

enum ButtonKind
{
    Primary,     // purple, the main action
    Secondary,   // outlined
    Ghost        // text only
}

sealed class RoundButton : ThemedControl
{
    bool _hover;
    bool _down;

    public ButtonKind Kind { get; set; } = ButtonKind.Secondary;

    /// <summary>When true the button resizes itself to fit its text.</summary>
    public bool FitToText { get; set; } = true;

    public RoundButton()
    {
        Cursor = Cursors.Hand;
        Size = new Size(Theme.S(90), Theme.S(34));
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(Theme.Measure(Text, Theme.Strong).Width + Theme.S(34), Theme.S(34));

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (FitToText) Size = GetPreferredSize(Size.Empty);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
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
        _down = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _down = true;
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _down = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color fill, border, text;

        if (!Enabled)
        {
            fill = Kind == ButtonKind.Primary ? Theme.Raised : BackColor;
            border = Kind == ButtonKind.Secondary ? Theme.Hairline : Color.Transparent;
            text = Theme.Faint;
        }
        else if (Kind == ButtonKind.Primary)
        {
            fill = _down ? Theme.AccentPressed : _hover ? Theme.AccentHover : Theme.Accent;
            border = Color.Transparent;
            text = Theme.OnAccent;
        }
        else if (Kind == ButtonKind.Secondary)
        {
            fill = _hover ? Theme.Raised : BackColor;
            border = Theme.Border;
            text = Theme.Text;
        }
        else
        {
            fill = _hover ? Theme.Raised : BackColor;
            border = Color.Transparent;
            text = _hover ? Theme.Text : Theme.Muted;
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Theme.FillRound(g, fill, rect, Theme.S(8));
        if (border != Color.Transparent) Theme.StrokeRound(g, border, rect, Theme.S(8));

        Theme.DrawText(g, Text, Theme.Strong, ClientRectangle, text, TextFormatFlags.HorizontalCenter);
    }
}

/// <summary>An on/off switch. Works like a CheckBox: Checked and CheckedChanged.</summary>
sealed class ToggleSwitch : ThemedControl
{
    bool _checked;

    public event EventHandler? CheckedChanged;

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

    public ToggleSwitch()
    {
        Cursor = Cursors.Hand;
        Size = new Size(Theme.S(42), Theme.S(24));
    }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var track = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Color trackColor = !Enabled ? Theme.Raised : _checked ? Theme.Accent : Theme.SwitchOff;
        Theme.FillRound(g, trackColor, track, Height / 2f);

        float knob = Height - Theme.S(8);
        float x = _checked ? Width - knob - Theme.S(4) : Theme.S(4);
        using var brush = new SolidBrush(Enabled ? Color.White : Theme.Muted);
        g.FillEllipse(brush, x, (Height - knob) / 2f, knob, knob);
    }
}

/// <summary>A row of mutually exclusive choices. Works like a ComboBox: SelectedIndex and SelectedIndexChanged.</summary>
sealed class SegmentedControl : ThemedControl
{
    string[] _items = Array.Empty<string>();
    int _selected = -1;
    int _hover = -1;

    public event EventHandler? SelectedIndexChanged;

    public string[] Items
    {
        get => _items;
        set
        {
            _items = value;
            Size = GetPreferredSize(Size.Empty);
            Invalidate();
        }
    }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (value == _selected) return;
            _selected = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public SegmentedControl()
    {
        Cursor = Cursors.Hand;
        Size = new Size(Theme.S(120), Theme.S(32));
    }

    static int SegmentWidth(string text) => Theme.Measure(text, Theme.Body).Width + Theme.S(26);

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = 4;
        foreach (string item in _items) width += SegmentWidth(item);
        return new Size(width, Theme.S(32));
    }

    Rectangle SegmentRect(int index)
    {
        int x = 2;
        for (int i = 0; i < index; i++) x += SegmentWidth(_items[i]);
        return new Rectangle(x, 2, SegmentWidth(_items[index]), Height - 4);
    }

    int HitTest(Point p)
    {
        for (int i = 0; i < _items.Length; i++)
            if (SegmentRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hit = HitTest(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            int hit = HitTest(e.Location);
            if (hit >= 0) SelectedIndex = hit;
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var outer = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Theme.FillRound(g, Theme.Field, outer, Theme.S(8));
        Theme.StrokeRound(g, Theme.Border, outer, Theme.S(8));

        for (int i = 0; i < _items.Length; i++)
        {
            Rectangle r = SegmentRect(i);
            bool selected = i == _selected;

            if (selected) Theme.FillRound(g, Theme.Accent, r, Theme.S(6));
            else if (i == _hover) Theme.FillRound(g, Theme.Raised, r, Theme.S(6));

            Color text = selected ? Theme.OnAccent : i == _hover ? Theme.Text : Theme.Muted;
            Theme.DrawText(g, _items[i], selected ? Theme.Strong : Theme.Body, r, text, TextFormatFlags.HorizontalCenter);
        }
    }
}

/// <summary>A number with - and + buttons. Works like a NumericUpDown: Value, Minimum, Maximum, ValueChanged.</summary>
sealed class StepperBox : ThemedControl
{
    decimal _value;
    int _hover;   // 0 = none, 1 = minus, 2 = plus

    public decimal Minimum { get; set; }
    public decimal Maximum { get; set; } = 100;
    public string Suffix { get; set; } = "";

    /// <summary>How much one click on + or - (or one mouse wheel notch) changes the value.</summary>
    public decimal Step { get; set; } = 1;

    public event EventHandler? ValueChanged;

    public decimal Value
    {
        get => _value;
        set
        {
            decimal v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public StepperBox()
    {
        Cursor = Cursors.Hand;
        Size = new Size(Theme.S(124), Theme.S(32));
    }

    Rectangle MinusRect => new(0, 0, Height, Height);
    Rectangle PlusRect => new(Width - Height, 0, Height, Height);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hover = MinusRect.Contains(e.Location) ? 1 : PlusRect.Contains(e.Location) ? 2 : 0;
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = 0;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (MinusRect.Contains(e.Location)) Value -= Step;
            else if (PlusRect.Contains(e.Location)) Value += Step;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Value += e.Delta > 0 ? Step : -Step;
        base.OnMouseWheel(e);
    }

    void DrawGlyph(Graphics g, Rectangle r, bool plus, bool hot)
    {
        using var pen = new Pen(hot ? Theme.Accent : Theme.Muted, Math.Max(1.5f, Theme.S(2) * 0.8f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        int cx = r.X + r.Width / 2;
        int cy = r.Y + r.Height / 2;
        int d = Theme.S(5);
        g.DrawLine(pen, cx - d, cy, cx + d, cy);
        if (plus) g.DrawLine(pen, cx, cy - d, cx, cy + d);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var outer = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Theme.FillRound(g, Theme.Field, outer, Theme.S(8));
        Theme.StrokeRound(g, Theme.Border, outer, Theme.S(8));

        DrawGlyph(g, MinusRect, plus: false, hot: _hover == 1);
        DrawGlyph(g, PlusRect, plus: true, hot: _hover == 2);

        Theme.DrawText(g, _value.ToString("0") + Suffix, Theme.Body,
            new Rectangle(Height, 0, Math.Max(0, Width - 2 * Height), Height), Theme.Text, TextFormatFlags.HorizontalCenter);
    }
}

/// <summary>A text box with a rounded dark border that lights up purple while you type in it.</summary>
sealed class FieldBox : Panel
{
    public TextBox Inner { get; }

    public FieldBox() : this(null) { }

    public FieldBox(TextBox? inner)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        BackColor = Theme.Window;

        Inner = inner ?? new TextBox();
        Inner.BorderStyle = BorderStyle.None;
        Inner.BackColor = Theme.Field;
        Inner.ForeColor = Theme.Text;
        Inner.Font = Theme.Body;
        Inner.GotFocus += (_, _) => Invalidate();
        Inner.LostFocus += (_, _) => Invalidate();
        Controls.Add(Inner);

        // Last on purpose: changing the height runs PositionInner(), which needs Inner to exist.
        Height = Theme.S(34);
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => Inner.Text;
        set => Inner.Text = value;
    }

    public string PlaceholderText
    {
        get => Inner.PlaceholderText;
        set => Inner.PlaceholderText = value;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        PositionInner();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PositionInner();
    }

    void PositionInner()
    {
        if (Inner is null) return;   // can be called while the control is still being constructed

        int pad = Theme.S(11);
        int h = Inner.PreferredHeight;
        Inner.SetBounds(pad, Math.Max(0, (Height - h) / 2), Math.Max(10, Width - 2 * pad), h);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Inner.Focus();   // clicking the padding around the text also focuses the box
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Theme.FillRound(g, Theme.Field, rect, Theme.S(8));
        Theme.StrokeRound(g, Inner.Focused ? Theme.Accent : Theme.Border, rect, Theme.S(8));
    }
}
