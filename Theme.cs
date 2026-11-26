using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// What is left of the WinForms look now that the window is a web page: the app icon (for the windows, the tray and the
/// login window) and the colour of the title bar.
/// </summary>
static class Theme
{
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

    // ---- title bar (silently skipped where Windows doesn't support it) --------------------------------------
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>A dark or a light title bar, to match the page's theme.</summary>
    public static void SetTitleBar(Form form, bool dark)
    {
        if (!form.IsHandleCreated) return;
        try
        {
            int on = dark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int));   // Windows 11 / newer Windows 10
            DwmSetWindowAttribute(form.Handle, 19, ref on, sizeof(int));   // older Windows 10 builds
        }
        catch
        {
            // Not available: the title bar keeps Windows' colour.
        }
    }
}
