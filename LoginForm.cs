using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FluxFlow;

/// <summary>
/// Shows the real roblox.com login page (so passkeys, 2-step verification etc. all work) in a
/// temporary, isolated browser profile. As soon as you are signed in, the session cookie is
/// captured, the window closes and the temporary profile is deleted. Passwords are never seen.
/// </summary>
sealed class LoginForm : Form
{
    readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    readonly System.Windows.Forms.Timer _poll = new() { Interval = 1500 };
    readonly string _profileDir =
        Path.Combine(Path.GetTempPath(), "FluxFlowLogin_" + Guid.NewGuid().ToString("N"));

    bool _done;

    /// <summary>The .ROBLOSECURITY value, set when the dialog returns OK.</summary>
    public string? Cookie { get; private set; }

    public LoginForm()
    {
        Text = "Sign in to Roblox - this window closes by itself when you're logged in";
        if (Theme.AppIcon != null) Icon = Theme.AppIcon;
        ClientSize = new Size(520, 760);
        StartPosition = FormStartPosition.CenterParent;
        Controls.Add(_web);

        Load += async (_, _) => await InitAsync();
        _poll.Tick += async (_, _) => await CheckCookieAsync();
        FormClosed += (_, _) => Cleanup();
    }

    async Task InitAsync()
    {
        try
        {
            // A brand-new profile per login: nothing carries over between accounts.
            var env = await CoreWebView2Environment.CreateAsync(null, _profileDir);
            await _web.EnsureCoreWebView2Async(env);
            _web.CoreWebView2.Navigate("https://www.roblox.com/login");
            _poll.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Couldn't start the embedded browser. Make sure the Microsoft Edge WebView2 Runtime is " +
                "installed (it ships with current Windows 10/11).\n\n" + ex.Message,
                "FluxFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    async Task CheckCookieAsync()
    {
        if (_done || _web.CoreWebView2 == null) return;

        var cookies = await _web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com");
        var session = cookies.FirstOrDefault(c => c.Name == ".ROBLOSECURITY");

        if (session != null && !string.IsNullOrEmpty(session.Value))
        {
            _done = true;
            Cookie = session.Value;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    void Cleanup()
    {
        _poll.Stop();
        _web.Dispose();

        // The browser process needs a moment to release its files, so retry in the background.
        string dir = _profileDir;
        Task.Run(async () =>
        {
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                    return;
                }
                catch
                {
                    await Task.Delay(1000);
                }
            }
        });
    }
}
