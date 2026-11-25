using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FluxFlow;

sealed record RobloxUser(long Id, string Name, string DisplayName);

/// <summary>Where to send an account. Set JobId for an exact public server, or LinkCode/AccessCode for a private one.</summary>
sealed record LaunchTarget(long PlaceId, string? JobId = null, string? LinkCode = null, string? AccessCode = null);

/// <summary>The result of opening a roblox.com/share?code=...&amp;type=Server link as a particular account.</summary>
sealed record ResolvedPrivateServer(long PlaceId, string LinkCode, string Status)
{
    public bool IsValid => Status.Equals("Valid", StringComparison.OrdinalIgnoreCase);
}

sealed class RobloxApiException : Exception
{
    public RobloxApiException(string message) : base(message) { }
}

/// <summary>
/// Talks to Roblox the same way the website does. Requests are only made when you click something
/// (no background polling): Roblox treats cookie-based APIs as being for human use.
/// </summary>
static class RobloxApi
{
    const string ClientProcessName = "RobloxPlayerBeta";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,   // we attach the cookie ourselves, per account
            AutomaticDecompression = DecompressionMethods.All
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FluxFlow/1.0");
        return client;
    }

    /// <summary>Raised when Roblox hands out a fresh .ROBLOSECURITY value so it can be saved.</summary>
    public static event Action<Account>? CookieRotated;

    // ------------------------------------------------------------------ requests

    /// <summary>
    /// Sends a request with the account's cookie. If Roblox answers 403 with an x-csrf-token,
    /// the request is rebuilt and sent once more with that token. Rotated cookies are picked up.
    /// </summary>
    static async Task<HttpResponseMessage> SendWithAccountAsync(
        Account account, Func<HttpRequestMessage> build, CancellationToken ct)
    {
        string? csrf = null;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var req = build();
            req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + account.Cookie);
            if (csrf != null) req.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf);

            var resp = await Http.SendAsync(req, ct);
            TrackRotation(account, resp);

            if (resp.StatusCode == HttpStatusCode.Forbidden && csrf == null &&
                resp.Headers.TryGetValues("x-csrf-token", out var tokens))
            {
                csrf = tokens.First();
                resp.Dispose();
                continue;
            }

            return resp;
        }

        throw new RobloxApiException("Roblox kept asking for a new security token. Try again in a moment.");
    }

    static void TrackRotation(Account account, HttpResponseMessage resp)
    {
        if (!resp.Headers.TryGetValues("Set-Cookie", out var cookies)) return;

        const string prefix = ".ROBLOSECURITY=";
        foreach (string c in cookies)
        {
            if (!c.StartsWith(prefix, StringComparison.Ordinal)) continue;

            string value = c[prefix.Length..].Split(';')[0];
            if (value.Length > 20 && value != account.Cookie)
            {
                account.Cookie = value;
                CookieRotated?.Invoke(account);
            }
        }
    }

    // ------------------------------------------------------------------ account + ticket

    /// <summary>Returns the user this cookie belongs to, or null if Roblox doesn't accept it.</summary>
    /// <summary>
    /// Asks Roblox which of these accounts are in a game (the green dot on the website). Sent without any login.
    /// Returns user id -> presence type (see <see cref="Presence"/>); empty when Roblox doesn't answer.
    /// </summary>
    public static async Task<Dictionary<long, int>> GetPresenceAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return new();
        try
        {
            string body = System.Text.Json.JsonSerializer.Serialize(new { userIds });
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.PostAsync(Presence.Url, content, ct);
            if (!response.IsSuccessStatusCode) return new();
            return Presence.Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new();
        }
    }

    public static async Task<RobloxUser?> GetUserAsync(Account account, CancellationToken ct = default)
    {
        using var resp = await SendWithAccountAsync(account,
            () => new HttpRequestMessage(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated"), ct);

        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        return new RobloxUser(
            root.GetProperty("id").GetInt64(),
            root.GetProperty("name").GetString() ?? "",
            root.GetProperty("displayName").GetString() ?? "");
    }

    /// <summary>
    /// Gets a one-time launch ticket. Mirrors roblox.com: fetch a client assertion first and send it
    /// as the request body (falls back to an empty JSON object if that call fails).
    /// </summary>
    public static async Task<string> GetAuthTicketAsync(Account account, CancellationToken ct = default)
    {
        string body = "{}";
        try
        {
            using var assertion = await SendWithAccountAsync(account,
                () => new HttpRequestMessage(HttpMethod.Get, "https://auth.roblox.com/v1/client-assertion/"), ct);

            if (assertion.IsSuccessStatusCode)
            {
                string text = await assertion.Content.ReadAsStringAsync(ct);
                if (!string.IsNullOrWhiteSpace(text)) body = text;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException ||
                                   (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // Not fatal: the ticket call below may still work with an empty body.
        }

        using var resp = await SendWithAccountAsync(account, () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket");
            req.Headers.TryAddWithoutValidation("Referer", "https://www.roblox.com/games/");
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return req;
        }, ct);

        if (resp.Headers.TryGetValues("rbx-authentication-ticket", out var ticket))
            return ticket.First();

        throw new RobloxApiException(resp.StatusCode switch
        {
            HttpStatusCode.Unauthorized =>
                "Roblox rejected this account's saved login (expired, or it needs a verified session). " +
                "Remove the account and add it again.",
            HttpStatusCode.Forbidden =>
                "Roblox is asking for a verification step. Open roblox.com in a browser, sign in as this " +
                "account, complete it, then try again.",
            HttpStatusCode.TooManyRequests =>
                "Roblox is rate limiting requests. Wait a minute and try again.",
            _ => $"Roblox returned {(int)resp.StatusCode} when requesting a launch ticket."
        });
    }

    // ------------------------------------------------------------------ private servers

    /// <summary>Private server link codes are long digit strings (25-32 digits seen); accept a safe range.</summary>
    public static bool IsValidLinkCode(string? code) =>
        code != null && Regex.IsMatch(code, @"^\d{10,40}$");

    /// <summary>
    /// Opens a roblox.com/share?code=...&amp;type=Server link as THIS account (each account resolves the
    /// link with its own login) and returns the game's Place ID plus the private server link code.
    /// </summary>
    public static async Task<ResolvedPrivateServer> ResolvePrivateShareLinkAsync(
        Account account, string shareCode, CancellationToken ct = default)
    {
        using var resp = await SendWithAccountAsync(account, () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "https://apis.roblox.com/sharelinks/v1/resolve-link");
            req.Headers.TryAddWithoutValidation("Referer", "https://www.roblox.com/");
            req.Content = new StringContent(
                JsonSerializer.Serialize(new { linkId = shareCode, linkType = "Server" }),
                Encoding.UTF8, "application/json");
            return req;
        }, ct);

        if (!resp.IsSuccessStatusCode)
        {
            throw new RobloxApiException(resp.StatusCode switch
            {
                HttpStatusCode.Unauthorized =>
                    $"Roblox rejected {account.Username}'s saved login while opening the private server link. " +
                    "Remove the account and add it again.",
                HttpStatusCode.Forbidden =>
                    "Roblox wants a verification step for this account before it will open the link. Open " +
                    "roblox.com in a browser, sign in as this account, complete it, then try again.",
                HttpStatusCode.TooManyRequests =>
                    "Roblox is rate limiting requests. Wait a minute and try again.",
                _ => $"Roblox returned {(int)resp.StatusCode} when opening the private server link."
            });
        }

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));

        if (!doc.RootElement.TryGetProperty("privateServerInviteData", out var data) ||
            data.ValueKind != JsonValueKind.Object)
        {
            throw new RobloxApiException(
                "Roblox didn't return a private server for that link. The owner may have reset or deleted it.");
        }

        string status = data.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetString() ?? "" : "";

        long placeId = data.TryGetProperty("placeId", out var p) && p.TryGetInt64(out long pid) ? pid : 0;

        string linkCode = "";
        if (data.TryGetProperty("linkCode", out var l))
            linkCode = l.ValueKind == JsonValueKind.String ? l.GetString() ?? "" : l.GetRawText();

        if (placeId <= 0 || !IsValidLinkCode(linkCode))
        {
            throw new RobloxApiException(
                $"That private server link isn't usable (status: {(status.Length > 0 ? status : "unknown")}).");
        }

        return new ResolvedPrivateServer(placeId, linkCode, status);
    }

    // ------------------------------------------------------------------ launching

    /// <summary>Accepts a plain Place ID or a roblox.com/games/... link.</summary>
    public static bool TryParsePlaceId(string? input, out long placeId)
    {
        placeId = 0;
        input = input?.Trim();
        if (string.IsNullOrEmpty(input)) return false;

        if (long.TryParse(input, out placeId) && placeId > 0) return true;

        var m = Regex.Match(input, @"roblox\.com/(?:[a-z]{2}/)?games/(\d+)", RegexOptions.IgnoreCase);
        if (!m.Success) m = Regex.Match(input, @"[?&]placeId=(\d+)", RegexOptions.IgnoreCase);

        return m.Success && long.TryParse(m.Groups[1].Value, out placeId) && placeId > 0;
    }

    /// <summary>
    /// Hands the ticket to Roblox through its registered roblox-player: handler, so whatever launcher
    /// you normally use (Roblox's own, or a bootstrapper) starts the client.
    /// The server ID, access code and link code are re-validated here before they go into the URL.
    /// </summary>
    public static void Launch(string ticket, LaunchTarget target)
    {
        long tracker = Random.Shared.NextInt64(100_000_000_000L, 130_000_000_000L);
        long placeId = target.PlaceId;

        Guid job = default, access = default;
        if (target.JobId != null && !Guid.TryParse(target.JobId, out job))
            throw new RobloxApiException("The server (job) ID isn't a valid GUID.");
        if (target.AccessCode != null && !Guid.TryParse(target.AccessCode, out access))
            throw new RobloxApiException("The private server access code isn't valid.");
        if (target.LinkCode != null && !IsValidLinkCode(target.LinkCode))
            throw new RobloxApiException("The private server link code isn't valid.");

        var url = new StringBuilder("https://www.roblox.com/Game/PlaceLauncher.ashx");
        if (target.LinkCode != null || target.AccessCode != null)
        {
            url.Append($"?request=RequestPrivateGame&browserTrackerId={tracker}&placeId={placeId}");
            if (target.AccessCode != null) url.Append($"&accessCode={access}");
            if (target.LinkCode != null) url.Append($"&linkCode={target.LinkCode}");
        }
        else if (target.JobId != null)
        {
            url.Append($"?request=RequestGameJob&browserTrackerId={tracker}&placeId={placeId}&gameId={job}");
        }
        else
        {
            url.Append($"?request=RequestGame&browserTrackerId={tracker}&placeId={placeId}");
        }
        url.Append($"&isPlayTogetherGame=false&joinAttemptId={Guid.NewGuid()}&joinAttemptOrigin=PlayButton");

        string uri =
            "roblox-player:1+launchmode:play" +
            $"+gameinfo:{ticket}" +
            $"+launchtime:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}" +
            $"+placelauncherurl:{Uri.EscapeDataString(url.ToString())}" +
            $"+browsertrackerid:{tracker}" +
            "+robloxLocale:en_us+gameLocale:en_us+LaunchExp:InApp";

        // Dispose immediately: we never keep a handle to the Roblox process around.
        using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }

    // ------------------------------------------------------------------ running clients

    public static List<(int Pid, DateTime? Started)> GetInstances()
    {
        var list = new List<(int, DateTime?)>();
        foreach (var p in Process.GetProcessesByName(ClientProcessName))
        {
            using (p)
            {
                DateTime? started = null;
                try { started = p.StartTime; } catch { /* access denied / exited */ }
                list.Add((p.Id, started));
            }
        }
        return list;
    }

    /// <summary>Asks the window to close, then ends the process if it hasn't gone after ~3 s. Blocking.</summary>
    public static void Close(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.CloseMainWindow();
            if (!p.WaitForExit(3000)) p.Kill();
        }
        catch { /* already gone */ }
    }
}
