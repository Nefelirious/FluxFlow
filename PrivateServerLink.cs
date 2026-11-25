using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using System.Web;

namespace FluxFlow;

/// <summary>
/// What a pasted private server link turned out to be. Exactly one of these situations applies:
///  - ShareCode set:  new-style link (roblox.com/share?code=...&amp;type=Server); must be resolved per account.
///  - LinkCode set:   classic link (...?privateServerLinkCode=...) or a bare link code; usable as it is.
///  - AccessCode set: roblox://...accessCode=... style link; usable as it is.
/// PlaceId is only known when the link itself says which game it belongs to.
/// </summary>
sealed record PrivateServerTarget(long? PlaceId, string? LinkCode, string? AccessCode, string? ShareCode);

static class PrivateServerLink
{
    static readonly Regex ShareCodePattern = new(@"^[A-Za-z0-9_-]{6,128}$");
    static readonly Regex PlaceInPath = new(@"/games/(\d+)", RegexOptions.IgnoreCase);
    static readonly Regex BareLinkCode = new(@"^\d{20,40}$");

    /// <summary>Nothing here touches the network: it only reads the text.</summary>
    public static bool TryParse(
        string? input,
        [NotNullWhen(true)] out PrivateServerTarget? target,
        out string? error)
    {
        target = null;
        error = null;

        input = input?.Trim();
        if (string.IsNullOrEmpty(input))
        {
            error = "Paste a private server link first.";
            return false;
        }

        // A bare link code: a long run of digits. (Place IDs are much shorter.)
        if (BareLinkCode.IsMatch(input))
        {
            target = new PrivateServerTarget(null, input, null, null);
            return true;
        }

        // Allow "www.roblox.com/..." pasted without the https:// part.
        string text = input.Contains("://") ? input : "https://" + input;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            error = "That doesn't look like a link.";
            return false;
        }

        bool isWeb = (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
                     (uri.Host.Equals("roblox.com", StringComparison.OrdinalIgnoreCase) ||
                      uri.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase));
        bool isApp = uri.Scheme.Equals("roblox", StringComparison.OrdinalIgnoreCase);

        if (!isWeb && !isApp)
        {
            error = "Only roblox.com links are supported.";
            return false;
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        string path = uri.AbsolutePath;

        // ---- New style: roblox.com/share?code=...&type=Server
        if (path.StartsWith("/share", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(query["v"], "v2", StringComparison.OrdinalIgnoreCase))
            {
                error = "This launcher can't read the newer \"v2\" share links yet. " +
                        "Use a link of the form roblox.com/share?code=...&type=Server instead.";
                return false;
            }

            if (!string.Equals(query["type"], "Server", StringComparison.OrdinalIgnoreCase))
            {
                error = "That's a Roblox share link, but not one for a private server " +
                        "(a private server link ends in type=Server).";
                return false;
            }

            string? code = query["code"];
            if (code == null || !ShareCodePattern.IsMatch(code))
            {
                error = "The code in that share link doesn't look valid.";
                return false;
            }

            target = new PrivateServerTarget(null, null, null, code);
            return true;
        }

        // ---- Classic web links and roblox:// links
        string? link = query["privateServerLinkCode"] ?? query["linkCode"];
        string? access = query["accessCode"];

        long? place = null;
        var m = PlaceInPath.Match(path);
        if (m.Success && long.TryParse(m.Groups[1].Value, out long fromPath) && fromPath > 0)
            place = fromPath;
        else if (long.TryParse(query["placeId"], out long fromQuery) && fromQuery > 0)
            place = fromQuery;

        if (link != null && !RobloxApi.IsValidLinkCode(link))
        {
            error = "The private server link code in that link doesn't look valid.";
            return false;
        }

        string? accessNormalised = null;
        if (access != null)
        {
            if (!Guid.TryParse(access, out var guid))
            {
                error = "The access code in that link doesn't look valid.";
                return false;
            }
            accessNormalised = guid.ToString();
        }

        if (link == null && accessNormalised == null)
        {
            error = "Couldn't find a private server code in that link. Use the server's link from the game's " +
                    "\"Servers\" tab (it contains privateServerLinkCode or share?code=...&type=Server).";
            return false;
        }

        target = new PrivateServerTarget(place, link, accessNormalised, null);
        return true;
    }
}
