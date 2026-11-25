using System.Security.Cryptography;
using System.Text.Json;

namespace FluxFlow;

/// <summary>A newer FluxFlow release on GitHub.</summary>
sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string ZipName, string ZipUrl, string SumsUrl);

/// <summary>
/// The deciding and checking part of the updater (the downloading and replacing is in Updater.cs):
/// reading GitHub's "latest release" answer, comparing versions, and checking a download against the release's
/// SHA-256 checksum list. Only finished releases are offered: test versions (a dash in the tag, like v1.6.0-beta) and
/// releases without a checksum list never are.
/// </summary>
static class UpdateCheck
{
    /// <summary>"v1.6.0" or "V1.6" -> 1.6.0. False for test versions and anything that isn't a version.</summary>
    public static bool TryParseTag(string tag, out Version? version)
    {
        version = null;
        string t = tag.Trim().TrimStart('v', 'V');
        if (t.Contains('-') || !Version.TryParse(t, out Version? v)) return false;
        version = new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
        return true;
    }

    /// <summary>Compares major.minor.patch only (the running app's version has a 4th number that is always 0).</summary>
    public static bool IsNewer(Version remote, Version local)
    {
        var a = new Version(remote.Major, Math.Max(0, remote.Minor), Math.Max(0, remote.Build));
        var b = new Version(local.Major, Math.Max(0, local.Minor), Math.Max(0, local.Build));
        return a > b;
    }

    /// <summary>Reads GitHub's answer for a release. Null if it isn't a usable finished release for Windows.</summary>
    public static UpdateInfo? ParseRelease(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement r = doc.RootElement;
            if (Bool(r, "prerelease") || Bool(r, "draft")) return null;
            string tag = Str(r, "tag_name");
            if (!TryParseTag(tag, out Version? version) || version == null) return null;
            if (!r.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array) return null;

            string? zipName = null, zipUrl = null, sumsUrl = null;
            foreach (JsonElement a in assets.EnumerateArray())
            {
                string name = Str(a, "name"), url = Str(a, "browser_download_url");
                if (!url.StartsWith("https://", StringComparison.Ordinal)) continue;
                if (name.StartsWith("FluxFlow-V", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipName = name;
                    zipUrl = url;
                }
                else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    sumsUrl = url;
                }
            }
            if (zipName == null || zipUrl == null || sumsUrl == null) return null;
            return new UpdateInfo(version, tag, Str(r, "html_url"), zipName, zipUrl, sumsUrl);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The checksum for a file in a "sha256sum" list ("HASH  NAME" per line), or null.</summary>
    public static string? HashFor(string sums, string fileName)
    {
        foreach (string raw in sums.Split('\n'))
        {
            string line = raw.Trim();
            int space = line.IndexOf(' ');
            if (space <= 0) continue;
            string hash = line[..space];
            string name = line[space..].Trim().TrimStart('*');
            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase) && hash.Length == 64) return hash.ToLowerInvariant();
        }
        return null;
    }

    /// <summary>True if the data has exactly this SHA-256 checksum.</summary>
    public static bool Matches(byte[] data, string expectedHex) =>
        Convert.ToHexString(SHA256.HashData(data)).Equals(expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
}
