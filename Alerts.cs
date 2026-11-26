using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FluxFlow;

/// <summary>
/// Tells you something went wrong while you're away: a few beeps on this PC and/or a Discord message
/// (which reaches your phone through the Discord app).
///
/// Nothing is ever sent anywhere except to the Discord webhook address you paste in, and that address
/// must really be a Discord one. The message contains only the alert text (and, if you switched it on, a picture of
/// the Roblox window), never your accounts or logins.
/// </summary>
sealed class Alerter
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };   // pictures take a moment on slow internet

    // Same idea as the account store: the saved webhook address is encrypted so only your Windows user can read it.
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FluxFlow.webhook.v1");

    static readonly string[] DiscordHosts = { "discord.com", "discordapp.com", "canary.discord.com", "ptb.discord.com" };

    /// <summary>Play a few beeps on this PC.</summary>
    public bool Beep { get; set; } = true;

    /// <summary>Discord webhook address (empty = no Discord message).</summary>
    public string WebhookUrl { get; set; } = "";

    /// <summary>Discord user ID to @mention in the message (empty = no ping). It's the long number, not the name.</summary>
    public string PingUserId { get; set; } = "";

    /// <summary>A Discord user ID is a long number (17-20 digits today; a little slack is allowed).</summary>
    public static bool IsValidUserId(string id) =>
        id.Length is >= 15 and <= 25 && id.All(char.IsAsciiDigit);

    public static bool IsValidWebhook(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;

        return uri.Scheme == Uri.UriSchemeHttps
            && DiscordHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal);
    }

    /// <summary>
    /// Sends a progress report: Discord only, no beep and no ping (it comes regularly and needs no action).
    /// Never throws; the result is a short sentence for the status line.
    /// </summary>
    public async Task<string> SendReportAsync(string message, byte[]? jpeg = null)
    {
        string url = WebhookUrl.Trim();
        if (url.Length == 0) return "no Discord webhook address is set (Progress page)";
        return await PostAsync(url, message, "", jpeg);
    }

    /// <summary>Sends the alert. Never throws; the result is a short sentence for the status line.</summary>
    public async Task<string> SendAsync(string message, byte[]? jpeg = null)
    {
        var done = new List<string>();

        if (Beep)
        {
            _ = Task.Run(PlayBeeps);
            done.Add("beep played");
        }

        string url = WebhookUrl.Trim();
        string ping = PingUserId.Trim();
        if (ping.Length > 0 && !IsValidUserId(ping))
        {
            done.Add("the Discord user ID isn't valid (it's a long number, so nobody was pinged)");
            ping = "";
        }

        if (url.Length > 0)
        {
            done.Add(await PostAsync(url, message, ping, jpeg));
        }

        if (done.Count == 0) return "nothing was sent (turn on the beep or add a Discord webhook address)";
        return string.Join(", ", done);
    }

    /// <summary>
    /// The JSON sent to Discord. The empty "parse" list in allowed_mentions means the message can never ping
    /// @everyone, @here or roles. The one exception is the single user ID you chose to be pinged.
    /// </summary>
    internal static string BuildPayload(string message, string pingUserId)
    {
        var allowed = new Dictionary<string, object> { ["parse"] = Array.Empty<string>() };
        if (pingUserId.Length > 0) allowed["users"] = new[] { pingUserId };

        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["username"] = "FluxFlow",
            ["content"] = pingUserId.Length > 0 ? $"<@{pingUserId}> {message}" : message,
            ["allowed_mentions"] = allowed
        });
    }

    static async Task<string> PostAsync(string url, string message, string pingUserId, byte[]? jpeg)
    {
        if (!IsValidWebhook(url))
            return "the Discord webhook address isn't valid (it should start with https://discord.com/api/webhooks/)";

        try
        {
            string json = BuildPayload(message, pingUserId);

            // With a picture, Discord wants a "form" upload: the message as payload_json and the picture as files[0].
            using HttpContent content = jpeg == null
                ? new StringContent(json, Encoding.UTF8, "application/json")
                : BuildUpload(json, jpeg);
            using HttpResponseMessage response = await Http.PostAsync(url, content);

            if (response.IsSuccessStatusCode) return jpeg == null ? "Discord message sent" : "Discord message with a screenshot sent";
            return $"Discord refused the message (HTTP {(int)response.StatusCode})";
        }
        catch (TaskCanceledException)
        {
            return "Discord didn't answer in time";
        }
        catch (HttpRequestException)
        {
            return "couldn't reach Discord (is the internet on?)";
        }
        catch (Exception ex)
        {
            return "couldn't send the Discord message (" + ex.GetType().Name + ")";
        }
    }

    static MultipartFormDataContent BuildUpload(string json, byte[] jpeg)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(json, Encoding.UTF8, "application/json"), "payload_json");
        var picture = new ByteArrayContent(jpeg);
        picture.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(picture, "files[0]", "fluxflow.jpg");
        return form;
    }

    static void PlayBeeps()
    {
        try
        {
            for (int i = 0; i < 3; i++)
            {
                Console.Beep(1000, 250);
                Thread.Sleep(120);
            }
        }
        catch
        {
            // Some PCs have no beeper; fall back to the Windows alert sound.
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { /* no sound device */ }
        }
    }

    // ------------------------------------------------------------------ encrypting the saved webhook address

    public static string ProtectSecret(string plain) =>
        plain.Length == 0
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));

    public static string UnprotectSecret(string blob)
    {
        if (blob.Length == 0) return "";

        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser));
        }
        catch
        {
            return "";   // saved by another Windows user, or damaged: just ask for it again
        }
    }
}

/// <summary>The saved Discord webhook address: encrypted with Windows DPAPI, so it lives here and not in Settings.cs.</summary>
static class SettingsWebhook
{
    public static string GetWebhook(this Settings s) => Alerter.UnprotectSecret(s.AlertWebhookProtected);
    public static void SetWebhook(this Settings s, string url) => s.AlertWebhookProtected = Alerter.ProtectSecret(url);
}
