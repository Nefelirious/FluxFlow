namespace FluxFlow;

/// <summary>
/// A small picture of the route map: every map marker the scans found, as a dot. Click a dot to add it to the walking
/// route (it gets the next number), click a numbered dot to take it out again. The lines show the walking order.
/// The green ring is where the player stood at the last scan.
/// </summary>
sealed class RouteMapPanel : ThemedControl
{
    RouteMap _map = new();

    public RouteMap Map
    {
        get => _map;
        set { _map = value; Invalidate(); }
    }

    /// <summary>Raised after a click changed the route.</summary>
    public event Action? RouteChanged;

    public RouteMapPanel()
    {
        Cursor = Cursors.Hand;
        BackColor = Theme.Field;
    }

    // map -> screen
    (float scale, float ox, float oy) Fit()
    {
        var pts = new List<PointF>(_map.Pins);
        if (_map.LastScanPos.HasValue) pts.Add(_map.LastScanPos.Value);
        if (pts.Count == 0) return (1, Width / 2f, Height / 2f);

        float x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
        float pad = Theme.S(26);
        float bw = Math.Max(40, x1 - x0), bh = Math.Max(40, y1 - y0);
        float scale = Math.Min((Width - 2 * pad) / bw, (Height - 2 * pad) / bh);
        scale = Math.Clamp(scale, 0.05f, 3f);
        float ox = (Width - bw * scale) / 2f - x0 * scale + (bw - (x1 - x0)) * scale / 2f;
        float oy = (Height - bh * scale) / 2f - y0 * scale + (bh - (y1 - y0)) * scale / 2f;
        return (scale, ox, oy);
    }

    PointF ToScreen(PointF p, (float scale, float ox, float oy) f) => new(p.X * f.scale + f.ox, p.Y * f.scale + f.oy);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _map.Pins.Count == 0) return;

        var f = Fit();
        int best = -1;
        double bestD = Theme.S(16);
        for (int i = 0; i < _map.Pins.Count; i++)
        {
            PointF s = ToScreen(_map.Pins[i], f);
            double d = Math.Sqrt((s.X - e.X) * (s.X - e.X) + (s.Y - e.Y) * (s.Y - e.Y));
            if (d < bestD) { bestD = d; best = i; }
        }
        if (best < 0) return;

        int at = _map.Route.IndexOf(best);
        if (at >= 0) _map.Route.RemoveAt(at);
        else _map.Route.Add(best);
        Invalidate();
        RouteChanged?.Invoke();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        var outer = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Theme.FillRound(g, Theme.Field, outer, Theme.S(8));
        Theme.StrokeRound(g, Theme.Border, outer, Theme.S(8));

        if (_map.Pins.Count == 0)
        {
            Theme.DrawText(g, "No markers yet. In the game, stand where your map markers show on the minimap, then press Scan markers.",
                Theme.Small, new Rectangle(Theme.S(14), 0, Width - Theme.S(28), Height), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        var f = Fit();

        // walking order
        if (_map.Route.Count > 1)
        {
            using var pen = new Pen(Color.FromArgb(120, Theme.Accent), 2f);
            for (int i = 1; i < _map.Route.Count; i++)
                g.DrawLine(pen, ToScreen(_map.Pins[_map.Route[i - 1]], f), ToScreen(_map.Pins[_map.Route[i]], f));
            using var dashed = new Pen(Color.FromArgb(70, Theme.Accent), 1.5f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            g.DrawLine(dashed, ToScreen(_map.Pins[_map.Route[^1]], f), ToScreen(_map.Pins[_map.Route[0]], f));
        }

        // where the player stood at the last scan
        if (_map.LastScanPos.HasValue)
        {
            PointF s = ToScreen(_map.LastScanPos.Value, f);
            using var pen = new Pen(Theme.Dot, 2f);
            float r = Theme.S(8);
            g.DrawEllipse(pen, s.X - r, s.Y - r, 2 * r, 2 * r);
        }

        float rad = Theme.S(11);
        for (int i = 0; i < _map.Pins.Count; i++)
        {
            PointF s = ToScreen(_map.Pins[i], f);
            int order = _map.Route.IndexOf(i);
            bool on = order >= 0;
            using var fill = new SolidBrush(on ? Theme.Accent : Theme.Raised);
            using var edge = new Pen(on ? Theme.AccentHover : Theme.Faint, 1.5f);
            g.FillEllipse(fill, s.X - rad, s.Y - rad, 2 * rad, 2 * rad);
            g.DrawEllipse(edge, s.X - rad, s.Y - rad, 2 * rad, 2 * rad);
            Theme.DrawText(g, on ? (order + 1).ToString() : "", Theme.Small,
                new Rectangle((int)(s.X - rad), (int)(s.Y - rad), (int)(2 * rad), (int)(2 * rad)), Theme.OnAccent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
