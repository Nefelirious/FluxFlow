using FluxFlow;

namespace FluxFlow.Tests;

static class WebHostTests
{
    public static void Run()
    {
        T.Check(NavPolicy.Decide("https://fluxflow.local/index.html#grind") == NavDecision.Allow, "own page");
        T.Check(NavPolicy.Decide("HTTPS://FluxFlow.Local/") == NavDecision.Allow, "host and scheme are case-insensitive");
        T.Check(NavPolicy.Decide("https://fluxflow.local.evil.com/") == NavDecision.OpenOutside && NavPolicy.Decide("https://fluxflow.local@evil.com/") == NavDecision.OpenOutside, "look-alike hosts are not ours");
        T.Check(NavPolicy.Decide("https://user:pw@fluxflow.local/") != NavDecision.Allow, "user info is not ours");
        T.Check(NavPolicy.Decide("https://fluxflow.local:8443/") != NavDecision.Allow, "other ports are not ours");
        T.Check(NavPolicy.Decide("http://fluxflow.local/") == NavDecision.OpenOutside, "plain http is not ours");
        T.Check(NavPolicy.Decide("https://github.com/x/FluxFlow") == NavDecision.OpenOutside, "links open in the browser");
        foreach (string u in new[] { "file:///C:/x", "javascript:alert(1)", "data:text/html,hi", "about:blank", "nonsense", "", "/index.html" })
            T.Check(NavPolicy.Decide(u) == NavDecision.Block, "blocked: " + u);

        var index = WebAssets.Index(new[] { "web/index.html", "web/js\\app.js", "web/fonts/InterVariable.woff2", "FluxFlow.ico" });
        T.Check(index.ContainsKey("web/js/app.js") && index["web/js/app.js"] == "web/js\\app.js" && !index.ContainsKey("FluxFlow.ico"), "manifest names are normalised");
        T.Check(WebAssets.TryResolve("https://fluxflow.local/", index, out string r1, out string c1) && r1 == "web/index.html" && c1.StartsWith("text/html"), "/ is the index");
        T.Check(WebAssets.TryResolve("https://fluxflow.local/js/app.js?v=2", index, out string r2, out string c2) && r2 == "web/js\\app.js" && c2.StartsWith("text/javascript"), "query ignored, real name returned");
        T.Check(WebAssets.TryResolve("https://fluxflow.local/fonts/InterVariable.woff2#x", index, out _, out string c3) && c3 == "font/woff2", "fragment ignored, font type");
        foreach (string u in new[] { "https://fluxflow.local/../Settings.cs", "https://fluxflow.local/js/%2e%2e/x.js", "https://fluxflow.local/js\\app.js", "https://fluxflow.local//js/app.js", "https://fluxflow.local/missing.js", "https://other.com/index.html", "https://fluxflow.local/index.exe", "https://fluxflow.local/js/./app.js" })
            T.Check(!WebAssets.TryResolve(u, index, out _, out _), "refused: " + u);

        // Each guard on its own: the index is hand-built so it holds a file under the exact spelling the guard refuses,
        // so the request would resolve if (and only if) that one guard were missing.
        var trap = new Dictionary<string, string>
        {
            ["web/index.html"] = "web/index.html",
            ["web/js/app.js"] = "web/js/app.js",
            ["web/js\\app.js"] = "web/js\\app.js",
            ["web//js/app.js"] = "web//js/app.js",
            ["web/js/../index.html"] = "web/js/../index.html",
            ["web/%69ndex.html"] = "web/%69ndex.html",
        };
        T.Check(WebAssets.TryResolve("https://fluxflow.local/js/app.js", trap, out _, out _), "trap index: the plain path does resolve");
        T.Check(!WebAssets.TryResolve("https://fluxflow.local/js\\app.js", trap, out _, out _), "backslash guard");
        T.Check(!WebAssets.TryResolve("https://fluxflow.local/js/../index.html", trap, out _, out _), "dot-dot guard");
        T.Check(!WebAssets.TryResolve("https://fluxflow.local//js/app.js", trap, out _, out _), "double-slash guard");
        T.Check(!WebAssets.TryResolve("https://fluxflow.local/%69ndex.html", trap, out _, out _), "percent guard");
    }
}
