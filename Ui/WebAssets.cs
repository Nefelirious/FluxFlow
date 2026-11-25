namespace FluxFlow;

/// <summary>Maps a requested address to one of the web files embedded in the exe, refusing anything sneaky.</summary>
static class WebAssets
{
    const string Prefix = "web/";

    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".ico"] = "image/x-icon",
        [".woff2"] = "font/woff2",
        [".txt"] = "text/plain; charset=utf-8",
    };

    /// <summary>"web/js/app.js" -> the real embedded name (Windows builds may spell it "web/js\app.js"). Only names under web/.</summary>
    public static Dictionary<string, string> Index(IEnumerable<string> manifestNames)
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in manifestNames)
        {
            string key = name.Replace('\\', '/');
            if (key.StartsWith(Prefix, StringComparison.Ordinal)) index[key] = name;
        }
        return index;
    }

    public static bool TryResolve(string url, IReadOnlyDictionary<string, string> index, out string resource, out string contentType)
    {
        resource = ""; contentType = "";
        if (NavPolicy.Decide(url) != NavDecision.Allow) return false;

        // Judge the raw text: System.Uri turns "\" into "/" and folds "..", which would hide a bad path from us.
        int cut = url.IndexOfAny(new[] { '?', '#' });
        string raw = cut >= 0 ? url.Substring(0, cut) : url;
        int auth = raw.IndexOf("://", StringComparison.Ordinal);
        if (auth < 0) return false;
        int slash = raw.IndexOf('/', auth + 3);
        string path = slash < 0 ? "/" : raw.Substring(slash);
        if (path.Contains('\\') || path.Contains("..") || path.Contains("//") || path.Contains('%')) return false;

        string rel = path == "/" ? "index.html" : path.Substring(1);
        string ext = Path.GetExtension(rel);
        if (!Types.TryGetValue(ext, out string? type)) return false;
        if (!index.TryGetValue(Prefix + rel, out string? real)) return false;
        resource = real; contentType = type;
        return true;
    }
}
