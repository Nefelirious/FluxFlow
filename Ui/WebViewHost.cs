using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FluxFlow;

/// <summary>
/// The main window's page: one WebView2 control that shows the web files embedded in the exe, served from
/// https://fluxflow.local/ (an address only FluxFlow answers, so the page never needs the internet).
///
/// Rules:
///  - Only our own address loads inside it. Other web links open in the normal browser, everything else is blocked,
///    and no popup window ever opens.
///  - Messages are only taken from our own page, and nothing is sent to the page until it says it is ready.
///  - WebView2 is only used on the UI thread (the thread that made the parent window). Its events come there too,
///    and Post and SetBackground move themselves there when they are called from another thread.
///  - If the page crashes it is loaded again; if the whole browser crashes, a new control takes its place. The tools
///    keep running meanwhile, and the page gets everything again when it sends "ready". It recovers at most 3 times
///    in a row without a "ready" in between; at the next crash it stops trying (no endless crash loop next to Roblox)
///    and Failed says so.
///  - The page's browser profile keeps no typed form entries or passwords (the Discord webhook is typed there), and
///    things dropped on the window are ignored.
/// </summary>
sealed class WebViewHost : IDisposable
{
    const string Home = NavPolicy.Origin + "/";
    const string DarkAttribute = "data-theme=\"dark\"";   // exactly as written in web/index.html
    const string DownloadPage = "https://developer.microsoft.com/microsoft-edge/webview2/";
    const int RecreateTries = 3;    // tries to start a new browser after the old one died
    const int MaxRecoveries = 3;    // crash recoveries allowed in a row before giving up
    const string Advice = " Your tools keep running. Restart FluxFlow to get the window back; if it happens again, " +
                          "reinstall the Microsoft Edge WebView2 Runtime: " + DownloadPage;

    // The embedded web files by their "web/..." name, read once.
    static readonly Dictionary<string, string> Files =
        WebAssets.Index(typeof(WebViewHost).Assembly.GetManifestResourceNames());
    static readonly string? IndexHtml = Files.GetValueOrDefault("web/index.html");

    readonly Control _parent;
    readonly string _dataFolder;
    WebView2 _web;
    CoreWebView2Environment? _env;   // the environment of the running browser; null while (re)starting
    CoreWebView2? _core;             // the running browser whose events we listen to; null while (re)starting
    Color _background = Color.FromArgb(0x0B, 0x0C, 0x10);   // the dark theme's background until told otherwise
    bool _ready;                     // the current page sent "ready" and no new page has started loading since
    int _recoveries;                 // crash recoveries since our page last sent "ready"
    bool _gaveUp;                    // recovery stopped and Failed was raised; cleared if our page comes back
    bool _started, _recreating, _disposed;

    /// <summary>
    /// Every message from our page, as JSON text. The "ready" message comes here too (after PageReady).
    /// Handlers run inside WebView2's event: keep them quick, and put slow or modal work (a MessageBox, a file
    /// picker, an await on the user) on a later turn of the message loop, e.g. with BeginInvoke.
    /// </summary>
    public event Action<string>? Message;

    /// <summary>
    /// The page sent {"t":"ready"}: it is listening now. Comes again after every reload or crash.
    /// Handlers run inside WebView2's event, like Message's: keep them quick (posting init and state is fine).
    /// </summary>
    public event Action? PageReady;

    /// <summary>
    /// The window's page stopped working and recovery gave up (it kept crashing, or its browser couldn't start again):
    /// a short sentence to show the user. Raised once, on the UI thread and outside WebView2's events; again only if
    /// the page comes back and later fails again. The tools are not affected.
    /// </summary>
    public event Action<string>? Failed;

    /// <summary>
    /// The theme index.html is served with ("dark" or "light"; anything else is dark), so the first paint already has
    /// the right colours. The page's rules forbid inline scripts, so this can't be done by a script in the page.
    /// </summary>
    public string InitialTheme { get; set; } = "dark";

    /// <summary>Adds the (still empty) WebView2 control to parent, filling it. Make it on the UI thread.</summary>
    public WebViewHost(Control parent, string dataFolder)
    {
        _parent = parent;
        _dataFolder = dataFolder;
        _web = AddControl(-1);
    }

    /// <summary>A short message with Microsoft's download page when the WebView2 Runtime is missing; null when it is installed.</summary>
    public static string? MissingRuntimeMessage()
    {
        try
        {
            if (!string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString())) return null;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            // Missing: say so below.
        }
        return "FluxFlow needs the Microsoft Edge WebView2 Runtime to show its window, and it is not installed on this PC.\n\n" +
               "Download it for free from Microsoft (the \"Evergreen Bootstrapper\" is the easy one):\n" +
               DownloadPage + "\n\n" +
               "Then start FluxFlow again.";
    }

    /// <summary>
    /// Starts the browser with its own data folder, sets it up (our files, the link rules, no browser extras) and
    /// opens https://fluxflow.local/. Call it once, on the UI thread, when the parent window exists (e.g. in Load).
    /// Throws when the browser can't start.
    /// </summary>
    public async Task StartAsync(Color background)
    {
        if (_parent.InvokeRequired) throw new InvalidOperationException("WebViewHost.StartAsync must run on the UI thread.");
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) throw new InvalidOperationException("WebViewHost.StartAsync was already called.");
        _started = true;
        SetBackground(background);
        await OpenAsync(_web);
    }

    /// <summary>Sends one JSON message to the page. Does nothing until the page is ready: after "ready" it gets everything anyway.</summary>
    public void Post(string json)
    {
        if (_parent.InvokeRequired) { Later(() => Post(json)); return; }
        if (_disposed || !_ready || _core == null) return;
        try
        {
            _core.PostWebMessageAsJson(json);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // The browser went away just now: ProcessFailed brings it back, and the new page asks for everything.
        }
    }

    /// <summary>The colour shown before the page has drawn and between loads (use the theme's background colour).</summary>
    public void SetBackground(Color background)
    {
        if (_parent.InvokeRequired) { Later(() => SetBackground(background)); return; }
        if (_disposed) return;
        _background = Color.FromArgb(255, background);   // WebView2 only takes solid colours here
        Paint(_web);
    }

    /// <summary>Closes the browser and removes the control. UI thread only.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unhook();
        Message = null;
        PageReady = null;
        Failed = null;
        if (!_parent.IsDisposed) _parent.Controls.Remove(_web);
        Quietly(_web.Dispose);   // its browser may have died just now
    }

    // ------------------------------------------------------------------ starting, and starting again after a crash

    WebView2 AddControl(int index)
    {
        var web = new WebView2 { Dock = DockStyle.Fill };
        Paint(web);
        _parent.Controls.Add(web);
        if (index >= 0) _parent.Controls.SetChildIndex(web, index);   // the old control's place, so docking stays the same
        return web;
    }

    void Paint(WebView2 web)
    {
        web.BackColor = _background;   // the empty control, before the browser runs
        // Under the page, before it has drawn. Kept by the control until its browser starts. A browser that has just
        // died may refuse it; the control that replaces it gets the colour here anyway.
        Quietly(() => web.DefaultBackgroundColor = _background);
    }

    // Every await here comes back on the UI thread (no ConfigureAwait(false)): WebView2 must only be used there.
    async Task OpenAsync(WebView2 web)
    {
        var env = await CoreWebView2Environment.CreateAsync(null, _dataFolder);
        if (Stale(web)) return;
        try
        {
            await web.EnsureCoreWebView2Async(env);
        }
        catch (Exception) when (Stale(web))
        {
            return;   // closed or replaced while it was starting: nothing to report
        }
        if (Stale(web)) return;
        // A file or link dropped on the window does nothing (set once the browser runs, so an old Runtime that lacks
        // the setting can't break the start).
        Optional(() => web.AllowExternalDrop = false);
        _env = env;
        Hook(web.CoreWebView2);
        web.CoreWebView2.Navigate(Home);
    }

    /// <summary>True once this host is closed or web is no longer the current control.</summary>
    bool Stale(WebView2 web) => _disposed || !ReferenceEquals(web, _web);

    /// <summary>
    /// The browser process died, which leaves the control unusable: put a new control in its place and open the page
    /// again. A few tries, a little apart; if it still can't start, give up and say so through Failed.
    /// </summary>
    async Task RecreateAsync()
    {
        if (_disposed || _recreating) return;
        _recreating = true;
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                ReplaceControl();
                try
                {
                    await OpenAsync(_web);
                    return;
                }
                catch (Exception) when (attempt < RecreateTries)
                {
                    await Task.Delay(attempt * 1000);   // give the dead browser a moment to let go of the data folder
                    if (_disposed) return;
                }
            }
        }
        catch (Exception ex)
        {
            GiveUp($"FluxFlow's window crashed and its browser couldn't be started again ({ex.Message}).{Advice}");
        }
        finally
        {
            _recreating = false;
        }
    }

    /// <summary>Swaps the current control for a new, not yet started one. Never two controls, and no handlers left on the old one.</summary>
    void ReplaceControl()
    {
        WebView2 old = _web;
        Unhook();
        int index = _parent.Controls.GetChildIndex(old, false);
        _parent.Controls.Remove(old);
        Quietly(old.Dispose);   // its browser is already gone, so closing it may complain
        _web = AddControl(index);
    }

    void Hook(CoreWebView2 core)
    {
        // Dev tools only for the developer (FLUXFLOW_DEVTOOLS=1). Then right-click "Inspect", F12 and F5 work too,
        // because with the menu and the browser keys off there would be no way to open them.
        bool dev = Environment.GetEnvironmentVariable("FLUXFLOW_DEVTOOLS") == "1";
        CoreWebView2Settings s = core.Settings;
        s.AreDevToolsEnabled = dev;
        s.AreDefaultContextMenusEnabled = dev;
        s.AreBrowserAcceleratorKeysEnabled = dev;   // Ctrl+F, Ctrl+P, F5, F12 and the like
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        // Never keep what is typed into the page (the Discord webhook is typed there) in the browser profile on disk.
        Optional(() => s.IsGeneralAutofillEnabled = false);
        Optional(() => s.IsPasswordAutosaveEnabled = false);

        // Known before the first handler goes on, so Unhook can take them all off even if this stops halfway
        // (the browser dying right now). Nothing can be raised while this runs: events wait for the message loop.
        _core = core;
        AddFilter(core);
        core.WebResourceRequested += OnWebResourceRequested;
        core.NavigationStarting += OnNavigationStarting;
        core.NewWindowRequested += OnNewWindowRequested;
        core.ContentLoading += OnContentLoading;
        core.WebMessageReceived += OnWebMessageReceived;
        core.ProcessFailed += OnProcessFailed;
    }

    /// <summary>Stops listening to the current browser (each handler on its own: a dead browser may refuse some).</summary>
    void Unhook()
    {
        CoreWebView2? core = _core;
        _core = null;
        _env = null;
        _ready = false;
        if (core == null) return;
        Quietly(() => core.WebResourceRequested -= OnWebResourceRequested);
        Quietly(() => core.NavigationStarting -= OnNavigationStarting);
        Quietly(() => core.NewWindowRequested -= OnNewWindowRequested);
        Quietly(() => core.ContentLoading -= OnContentLoading);
        Quietly(() => core.WebMessageReceived -= OnWebMessageReceived);
        Quietly(() => core.ProcessFailed -= OnProcessFailed);
    }

    static void AddFilter(CoreWebView2 core)
    {
        const string everything = NavPolicy.Origin + "/*";
        try
        {
            core.AddWebResourceRequestedFilter(everything, CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
        }
        catch (NotImplementedException)
        {
            // An older WebView2 Runtime only knows this form. Fine here: the page has no frames or workers.
            core.AddWebResourceRequestedFilter(everything, CoreWebView2WebResourceContext.All);
        }
    }

    // ------------------------------------------------------------------ browser events (all on the UI thread)

    /// <summary>Answers every request to https://fluxflow.local/ from the embedded files; anything unknown gets 404.</summary>
    void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        CoreWebView2Environment? env = _env;
        if (env == null) return;
        Stream? body = null;
        if (WebAssets.TryResolve(e.Request.Uri, Files, out string resource, out string type)) body = OpenFile(resource);
        // WebView2 reads the body after this handler returns, so it is not disposed here. WebView2 holds on to it until
        // it has read it, then the GC frees it (embedded files and MemoryStreams hold no handles).
        e.Response = body == null
            ? Respond(env, new MemoryStream(), 404, "Not Found", null)
            : Respond(env, body, 200, "OK", type);
    }

    static CoreWebView2WebResourceResponse Respond(CoreWebView2Environment env, Stream body, int status, string reason, string? type)
    {
        CoreWebView2WebResourceResponse response =
            env.CreateWebResourceResponse(body, status, reason, type == null ? "" : "Content-Type: " + type);
        // Never keep a copy: after an update the exe has new files, and index.html changes with the theme.
        response.Headers.AppendHeader("Cache-Control", "no-store");
        return response;
    }

    /// <summary>An embedded file's content; index.html gets InitialTheme filled in.</summary>
    Stream? OpenFile(string resource)
    {
        Stream? file = typeof(WebViewHost).Assembly.GetManifestResourceStream(resource);
        if (file == null || resource != IndexHtml) return file;
        string html;
        using (var reader = new StreamReader(file, Encoding.UTF8)) html = reader.ReadToEnd();
        return new MemoryStream(Encoding.UTF8.GetBytes(WithTheme(html, InitialTheme)));
    }

    /// <summary>index.html with its data-theme="dark" attribute set to the wanted theme: "dark" or "light", anything else is dark.</summary>
    static string WithTheme(string html, string wanted)
    {
        string theme = wanted == "light" ? "light" : "dark";
        if (theme == "dark") return html;   // the file is written for dark
        int at = html.IndexOf(DarkAttribute, StringComparison.Ordinal);
        if (at < 0) return html;
        return html.Substring(0, at) + $"data-theme=\"{theme}\"" + html.Substring(at + DarkAttribute.Length);
    }

    /// <summary>Only our own address loads in the window. Other web links open in the normal browser; the rest is blocked.</summary>
    void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        NavDecision decision = NavPolicy.Decide(e.Uri);
        if (decision == NavDecision.Allow) return;
        e.Cancel = true;
        if (decision == NavDecision.OpenOutside) OpenOutside(e.Uri);
    }

    /// <summary>Links with target="_blank" and window.open: never a popup window; web links open in the normal browser.</summary>
    void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // Handled without a NewWindow: WebView2 opens nothing (the page's window object is a dummy that closes at once).
        e.Handled = true;
        if (NavPolicy.Decide(e.Uri) == NavDecision.OpenOutside) OpenOutside(e.Uri);
        // Our own address in a new window is dropped too: the page lives in this one window.
    }

    /// <summary>A new page starts loading (first start, reload, after a crash): the old one is gone, so wait for "ready" again.</summary>
    void OnContentLoading(object? sender, CoreWebView2ContentLoadingEventArgs e) => _ready = false;

    void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Exactly our origin: "https://fluxflow.local/" and what follows, so "https://fluxflow.local.evil.com/" is not ours.
        if (_core == null || !(e.Source ?? "").StartsWith(Home, StringComparison.Ordinal)) return;
        // bridge.js posts objects, so the message is read as JSON (TryGetWebMessageAsString would throw on an object).
        // Every message of ours is an object; anything else is dropped.
        string json = e.WebMessageAsJson;
        if (json == null || !json.StartsWith('{')) return;
        if (UiProtocol.TryParse(json, out UiIn msg) && msg.Type == "ready")
        {
            _ready = true;
            _recoveries = 0;    // the page works again, so earlier crashes don't count any more
            _gaveUp = false;
            Raise(() => PageReady?.Invoke());
        }
        Raise(() => Message?.Invoke(json));
    }

    void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                // The page's process died. WebView2 has started a new one (showing an error page): load ours again.
                // Not from inside this event, while WebView2 is still reporting the failure.
                _ready = false;
                if (!MayRecover()) break;
                Later(() =>
                {
                    CoreWebView2? core = _core;
                    if (core != null) Quietly(core.Reload);
                });
                break;
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                // The whole browser died and this control can't be used again: put a new one in its place.
                _ready = false;
                if (!MayRecover()) break;
                Later(() => _ = RecreateAsync());
                break;
            // GPU, utility and helper processes come back by themselves, and an unresponsive page may recover.
        }
    }

    /// <summary>
    /// Counts one more crash recovery (page reload or new browser). False once there have been more than MaxRecoveries
    /// since our page last sent "ready": then it gives up (Failed, once) instead of crashing and restarting forever.
    /// </summary>
    bool MayRecover()
    {
        if (_gaveUp) return false;
        if (++_recoveries <= MaxRecoveries) return true;
        GiveUp($"FluxFlow's window keeps crashing, so FluxFlow stopped reloading it.{Advice}");
        return false;
    }

    /// <summary>Stops recovering and tells the app once, a moment later (outside WebView2's events).</summary>
    void GiveUp(string text)
    {
        if (_gaveUp) return;
        _gaveUp = true;
        _ready = false;
        Later(() => Failed?.Invoke(text));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Opens a web link in the default browser, just after this event (starting a program inside a WebView2 event can stall it).</summary>
    void OpenOutside(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return;
        string link = uri.AbsoluteUri;   // escaped again by Uri, so the shell only ever gets one plain web address
        Later(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // No browser set up to open it: nothing more to do.
            }
        });
    }

    /// <summary>
    /// Calls the app's handler. If it throws, the error is thrown again just after, outside WebView2's event, so it
    /// reaches FluxFlow's error report (crash.log) instead of getting lost inside WebView2.
    /// </summary>
    void Raise(Action call)
    {
        try
        {
            call();
        }
        catch (Exception ex)
        {
            Rethrow(ex);
        }
    }

    void Rethrow(Exception ex)
    {
        ExceptionDispatchInfo error = ExceptionDispatchInfo.Capture(ex);
        Later(error.Throw);
    }

    /// <summary>Runs a call on the UI thread a moment later (never inside the current event). Dropped once closed.</summary>
    void Later(Action call)
    {
        if (_disposed || _parent.IsDisposed || !_parent.IsHandleCreated) return;
        try
        {
            _parent.BeginInvoke(() =>
            {
                if (!_disposed) call();
            });
        }
        catch (InvalidOperationException)
        {
            // The window is closing.
        }
    }

    /// <summary>Sets something an older WebView2 Runtime may not have; there it is skipped (the window works without it).</summary>
    static void Optional(Action set)
    {
        try
        {
            set();
        }
        catch (NotImplementedException)
        {
            // This Runtime doesn't know the setting.
        }
    }

    /// <summary>
    /// Runs a call on a browser that may already be gone, where failing is fine. A gone browser answers with a COM error
    /// (ArgumentException for "invalid argument", COMException for the rest), a disposed control with InvalidOperationException.
    /// </summary>
    static void Quietly(Action call)
    {
        try
        {
            call();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            // Gone already: nothing to undo.
        }
    }
}
