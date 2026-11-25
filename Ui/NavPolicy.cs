namespace FluxFlow;

/// <summary>What the window does with a link or navigation.</summary>
enum NavDecision { Allow, OpenOutside, Block }

/// <summary>
/// The one rule for what the web window may load: only our own private address loads inside it, other web links
/// open in the normal browser, and everything else (files, scripts, data pages, junk) is blocked.
/// </summary>
static class NavPolicy
{
    public const string Origin = "https://fluxflow.local";
    const string Host = "fluxflow.local";

    public static NavDecision Decide(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return NavDecision.Block;
        bool https = uri.Scheme == Uri.UriSchemeHttps;
        if (!https && uri.Scheme != Uri.UriSchemeHttp) return NavDecision.Block;
        if (uri.Host.Length == 0) return NavDecision.Block;
        bool ours = https && string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase)
            && uri.IsDefaultPort && uri.UserInfo.Length == 0;
        return ours ? NavDecision.Allow : NavDecision.OpenOutside;
    }
}
