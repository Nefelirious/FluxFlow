using FluxFlow;

namespace FluxFlow.Tests;

static class UpdateTests
{
    const string Latest = """
    {"tag_name":"v1.6.0","html_url":"https://github.com/someone/FluxFlow/releases/tag/v1.6.0","prerelease":false,"draft":false,
     "assets":[{"name":"FluxFlow-Mac-V1.zip","browser_download_url":"https://github.com/x/mac.zip","size":1300000},
               {"name":"FluxFlow-V1.6-win-x64.zip","browser_download_url":"https://github.com/x/win.zip","size":66000000},
               {"name":"SHA256SUMS.txt","browser_download_url":"https://github.com/x/sums.txt","size":200}]}
    """;

    public static void Run()
    {
        T.Check(UpdateCheck.TryParseTag("v1.6.0", out Version? v) && v == new Version(1, 6, 0), "tag v1.6.0 read");
        T.Check(UpdateCheck.TryParseTag("V1.5", out v) && v == new Version(1, 5, 0), "tag V1.5 read");
        T.Check(!UpdateCheck.TryParseTag("v1.6.0-beta", out _), "a test version (with a dash) is never offered");
        T.Check(!UpdateCheck.TryParseTag("latest", out _), "a tag that isn't a version is ignored");

        T.Check(UpdateCheck.IsNewer(new Version(1, 6, 0), new Version(1, 5, 0, 0)), "1.6 is newer than 1.5");
        T.Check(!UpdateCheck.IsNewer(new Version(1, 5, 0), new Version(1, 5, 0, 0)), "the same version is not newer");
        T.Check(!UpdateCheck.IsNewer(new Version(1, 4, 0), new Version(1, 5, 0, 0)), "an older version is not offered");
        T.Check(UpdateCheck.IsNewer(new Version(1, 5, 1), new Version(1, 5, 0, 0)), "1.5.1 is newer than 1.5");

        UpdateInfo? info = UpdateCheck.ParseRelease(Latest);
        T.Check(info != null && info.Version == new Version(1, 6, 0) && info.ZipName == "FluxFlow-V1.6-win-x64.zip" &&
                info.ZipUrl == "https://github.com/x/win.zip" && info.SumsUrl == "https://github.com/x/sums.txt",
            "release read: Windows zip and checksums found", info?.ToString() ?? "null");
        T.Check(UpdateCheck.ParseRelease(Latest.Replace("\"prerelease\":false", "\"prerelease\":true")) == null, "a pre-release is not offered");
        T.Check(UpdateCheck.ParseRelease(Latest.Replace("SHA256SUMS.txt", "notes.txt")) == null,
            "no checksum file: not offered (the download couldn't be checked)");
        T.Check(UpdateCheck.ParseRelease("{oops") == null, "a broken answer gives nothing");

        string sums = "aa11  FluxFlow-Mac-V1.zip\n" +
                      "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  FluxFlow-V1.6-win-x64.zip\n";
        T.Check(UpdateCheck.HashFor(sums, "FluxFlow-V1.6-win-x64.zip") == "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            "checksum for the Windows zip found");
        T.Check(UpdateCheck.HashFor(sums, "other.zip") == null, "no checksum for an unknown file");

        byte[] data = System.Text.Encoding.UTF8.GetBytes("hello");
        string good = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";   // SHA-256 of "hello"
        T.Check(UpdateCheck.Matches(data, good) && UpdateCheck.Matches(data, good.ToUpperInvariant()), "a correct download passes the check");
        T.Check(!UpdateCheck.Matches(data, good.Replace('2', '3')), "a changed download fails the check");
    }
}
