using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;

namespace FluxFlow;

/// <summary>
/// Updates FluxFlow from its GitHub releases, but only when you say yes.
///
/// 1. Asks GitHub for the newest finished release (api.github.com, no login, nothing about you is sent).
/// 2. If it is newer and you agree: downloads the Windows zip and the release's checksum list, and checks that the zip's
///    SHA-256 matches. A download that doesn't match is thrown away.
/// 3. Unpacks it, then a small PowerShell script waits for FluxFlow to close, copies the new files over the old ones
///    and starts FluxFlow again. Your accounts and settings are in %LOCALAPPDATA%\FluxFlow and are not touched.
/// </summary>
static class Updater
{
    /// <summary>The GitHub repository updates come from ("owner/name"). Filled in when the project is published.</summary>
    public const string Repo = "Nefelirious/FluxFlow";

    public static bool Configured => !Repo.StartsWith("OWNER/", StringComparison.Ordinal);

    public static string ReleasesPage => $"https://github.com/{Repo}/releases";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FluxFlow-updater");
        return client;
    }

    /// <summary>The newer release, or null (none, not newer, not set up, or GitHub didn't answer).</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        if (!Configured) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using HttpResponseMessage response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;   // 404 = no release yet
            UpdateInfo? info = UpdateCheck.ParseRelease(await response.Content.ReadAsStringAsync(ct));
            return info != null && UpdateCheck.IsNewer(info.Version, AppInfo.Version) ? info : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads, checks and prepares the update, and starts the script that installs it once FluxFlow has closed.
    /// Returns null when FluxFlow should close now, or a sentence saying why nothing was installed.
    /// </summary>
    public static async Task<string?> InstallAsync(UpdateInfo info, IProgress<string> progress, CancellationToken ct = default)
    {
        string appDir = AppContext.BaseDirectory;
        string exe = Environment.ProcessPath ?? Path.Combine(appDir, "FluxFlow.exe");
        if (!CanWrite(appDir))
            return "FluxFlow's folder can't be changed (for example because it is in Program Files). Download the new version from GitHub instead.";

        string work = Path.Combine(AppPaths.DataDir, "update");
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);

            progress.Report("Update: downloading the checksum list...");
            string sums = await Http.GetStringAsync(info.SumsUrl, ct);
            string? expected = UpdateCheck.HashFor(sums, info.ZipName);
            if (expected == null) return "The release has no checksum for its download, so nothing was installed.";

            progress.Report($"Update: downloading {info.ZipName} (about 65 MB)...");
            byte[] zip = await Http.GetByteArrayAsync(info.ZipUrl, ct);
            if (!UpdateCheck.Matches(zip, expected))
                return "The download doesn't match its checksum (damaged or changed), so nothing was installed.";

            progress.Report("Update: unpacking...");
            string zipPath = Path.Combine(work, info.ZipName);
            await File.WriteAllBytesAsync(zipPath, zip, ct);
            string staged = Path.Combine(work, "files");
            ZipFile.ExtractToDirectory(zipPath, staged);
            if (!File.Exists(Path.Combine(staged, "FluxFlow.exe"))) return "The download has no FluxFlow.exe in it, so nothing was installed.";

            string script = Path.Combine(work, "install-update.ps1");
            await File.WriteAllTextAsync(script, InstallScript, ct);

            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script,
                         "-ProcessId", Environment.ProcessId.ToString(), "-From", staged, "-To", appDir.TrimEnd('\\'), "-Exe", exe })
                start.ArgumentList.Add(arg);
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return "The update couldn't be downloaded or unpacked (" + ex.Message + "). Nothing was changed.";
        }
    }

    static bool CanWrite(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, ".fluxflow-write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Waits for FluxFlow to close, copies the new files over the old ones one by one (retrying while Windows still holds
    // the old program), then starts FluxFlow again. Writes what it did to install.log next to the download.
    internal const string InstallScript = """
        param([int]$ProcessId, [string]$From, [string]$To, [string]$Exe)
        $log = Join-Path (Split-Path $From) 'install.log'
        function Note($text) { Add-Content -Path $log -Value ((Get-Date -Format 'HH:mm:ss') + ' ' + $text) }
        Note "waiting for FluxFlow ($ProcessId) to close"
        try { Wait-Process -Id $ProcessId -Timeout 60 -ErrorAction SilentlyContinue } catch { }
        $files = Get-ChildItem -LiteralPath $From -Recurse -File
        $done = $false
        for ($i = 0; $i -lt 30 -and -not $done; $i++) {
            try {
                foreach ($f in $files) {
                    $rel = $f.FullName.Substring($From.Length).TrimStart('\', '/')
                    $dest = Join-Path $To $rel
                    $dir = Split-Path -Parent $dest
                    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
                    Copy-Item -LiteralPath $f.FullName -Destination $dest -Force -ErrorAction Stop
                }
                $done = $true
                Note "copied $($files.Count) files to $To"
            } catch {
                Note "try $($i + 1): $($_.Exception.Message)"
                Start-Sleep -Seconds 1
            }
        }
        if (-not $done) { Note 'could not replace the files; starting the old version' }
        Start-Process -FilePath $Exe
        """;
}
