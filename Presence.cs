using System.Text.Json;

namespace FluxFlow;

/// <summary>
/// Whether an account is in a game, according to Roblox itself (presence.roblox.com, the service that shows the green
/// "in game" dot on the website). FluxFlow asks without a login, so no cookie is sent for this.
/// </summary>
static class Presence
{
    public const int Unknown = -1, Offline = 0, Online = 1, InGame = 2, InStudio = 3;

    public const string Url = "https://presence.roblox.com/v1/presence/users";

    /// <summary>Reads Roblox's answer: user id -> presence type. A broken answer gives an empty list.</summary>
    public static Dictionary<long, int> Parse(string json)
    {
        var result = new Dictionary<long, int>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("userPresences", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
                return result;
            foreach (JsonElement p in list.EnumerateArray())
            {
                if (p.TryGetProperty("userId", out JsonElement id) && id.TryGetInt64(out long userId) &&
                    p.TryGetProperty("userPresenceType", out JsonElement type) && type.TryGetInt32(out int t))
                    result[userId] = t;
            }
        }
        catch (JsonException)
        {
        }
        return result;
    }

    public static string Label(int type) => type switch
    {
        Offline => "Offline",
        Online => "Online",
        InGame => "In game",
        InStudio => "In Studio",
        _ => ""
    };
}

/// <summary>What Roblox says about one account: the type now, since when, and when it was last seen in a game.</summary>
readonly record struct PresenceInfo(int Type, DateTime Since, DateTime? LastInGameAt);

/// <summary>Remembers the presence of each account over time (fed about once a minute).</summary>
sealed class PresenceTracker
{
    readonly Dictionary<long, PresenceInfo> _info = new();
    readonly object _lock = new();

    public void Update(Dictionary<long, int> latest, DateTime nowUtc)
    {
        lock (_lock)
        {
            foreach (var (userId, type) in latest)
            {
                _info.TryGetValue(userId, out PresenceInfo old);
                bool known = _info.ContainsKey(userId);
                DateTime since = known && old.Type == type ? old.Since : nowUtc;
                DateTime? lastInGame = type == Presence.InGame ? nowUtc : known ? old.LastInGameAt : null;
                _info[userId] = new PresenceInfo(type, since, lastInGame);
            }
        }
    }

    public PresenceInfo? Get(long userId)
    {
        lock (_lock) return _info.TryGetValue(userId, out PresenceInfo p) ? p : null;
    }
}
