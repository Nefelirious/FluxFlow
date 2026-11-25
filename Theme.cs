using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>The look of the app: colours, fonts, scaling and a few drawing helpers.</summary>
static class Theme
{
    // ---- scaling: every pixel size in the UI goes through S() so it grows with Windows display scaling -------
    public static float Scale { get; } = DetectScale();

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

    public static int S(int pixels) => (int)Math.Round(pixels * Scale);

    // ---- surfaces ------------------------------------------------------------------------------------------
    public static readonly Color Window = Color.FromArgb(0x15, 0x17, 0x1D);
    public static readonly Color Sidebar = Color.FromArgb(0x0F, 0x11, 0x16);
    public static readonly Color Field = Color.FromArgb(0x0F, 0x11, 0x16);
    public static readonly Color Raised = Color.FromArgb(0x22, 0x26, 0x34);
    public static readonly Color Hover = Color.FromArgb(0x1B, 0x1F, 0x29);
    public static readonly Color Border = Color.FromArgb(0x2A, 0x2F, 0x3D);
    public static readonly Color Hairline = Color.FromArgb(0x23, 0x28, 0x37);

    // ---- text ----------------------------------------------------------------------------------------------
    public static readonly Color Text = Color.FromArgb(0xE8, 0xEA, 0xF0);
    public static readonly Color TextStrong = Color.FromArgb(0xF2, 0xF4, 0xF9);
    public static readonly Color Muted = Color.FromArgb(0x8D, 0x93, 0xA6);
    public static readonly Color Faint = Color.FromArgb(0x5E, 0x64, 0x78);

    // ---- accent (purple) -----------------------------------------------------------------------------------
    public static readonly Color Accent = Color.FromArgb(0x8B, 0x5C, 0xF6);
    public static readonly Color AccentHover = Color.FromArgb(0x9D, 0x75, 0xF8);
    public static readonly Color AccentPressed = Color.FromArgb(0x7A, 0x4A, 0xE0);
    public static readonly Color OnAccent = Color.White;

    // ---- status colours ------------------------------------------------------------------------------------
    public static readonly Color Good = Color.FromArgb(0x7F, 0xD9, 0xAB);
    public static readonly Color GoodBack = Color.FromArgb(0x1C, 0x3A, 0x2D);
    public static readonly Color Bad = Color.FromArgb(0xF0, 0xA9, 0x8A);
    public static readonly Color BadBack = Color.FromArgb(0x3D, 0x2A, 0x22);
    public static readonly Color Dot = Color.FromArgb(0x4C, 0xC3, 0x8A);
    public static readonly Color SwitchOff = Color.FromArgb(0x3A, 0x40, 0x52);

    // ---- fonts ---------------------------------------------------------------------------------------------
    public static readonly Font Body = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font Strong = new("Segoe UI Semibold", 9.5f, FontStyle.Regular);
    public static readonly Font Small = new("Segoe UI", 8.5f, FontStyle.Regular);
    public static readonly Font Heading = new("Segoe UI Semibold", 11f, FontStyle.Regular);
    public static readonly Font Title = new("Segoe UI Semibold", 16f, FontStyle.Regular);

    // ---- app icon ------------------------------------------------------------------------------------------
    static Icon? _appIcon;

    /// <summary>The FluxFlow icon embedded in the program (null if it can't be loaded).</summary>
    public static Icon? AppIcon
    {
        get
        {
            if (_appIcon != null) return _appIcon;

            try
            {
                using var stream = typeof(Theme).Assembly.GetManifestResourceStream("FluxFlow.ico");
                if (stream != null) _appIcon = new Icon(stream);
            }
            catch
            {
                // No icon: windows just use the default one.
            }
            return _appIcon;
        }
    }

    // ---- drawing helpers -----------------------------------------------------------------------------------
    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();

        // Never round more than half of the shorter side. A shape exactly as tall as its corner diameter
        // (like a switch track) therefore becomes a full pill instead of a rectangle.
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2f);

        if (radius <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }

        float d = radius * 2;

        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRound(Graphics g, Color color, RectangleF rect, float radius)
    {
        using var path = RoundRect(rect, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void StrokeRound(Graphics g, Color color, RectangleF rect, float radius, float width = 1f)
    {
        using var path = RoundRect(rect, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    public static Size Measure(string text, Font font) =>
        TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);

    /// <summary>Single-line text, vertically centred in the rectangle, cut off with "..." if too long.</summary>
    public static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color,
        TextFormatFlags horizontal = TextFormatFlags.Left)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        TextRenderer.DrawText(g, text, font, bounds, color,
            horizontal | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    // ---- Windows 10/11 niceties (silently skipped where unsupported) ---------------------------------------
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string? subIdList);

    /// <summary>Dark title bar to match the dark window.</summary>
    public static void DarkTitleBar(Form form)
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int));   // Windows 11 / newer Windows 10
            DwmSetWindowAttribute(form.Handle, 19, ref on, sizeof(int));   // older Windows 10 builds
        }
        catch
        {
            // Not available: the title bar just stays light.
        }
    }

    /// <summary>Dark scroll bars for a scrolling panel.</summary>
    public static void DarkScrollbars(Control control)
    {
        try
        {
            SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        }
        catch
        {
            // Not available: the scroll bar just stays light.
        }
    }
}
