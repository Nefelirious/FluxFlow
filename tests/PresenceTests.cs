using FluxFlow;

namespace FluxFlow.Tests;

static class PresenceTests
{
    static readonly DateTime T0 = new(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc);

    public static void Run()
    {
        // The answer of presence.roblox.com/v1/presence/users (without a login the game details are null).
        var map = Presence.Parse("""{"userPresences":[{"userPresenceType":2,"lastLocation":"","placeId":null,"userId":42},""" +
                                 """{"userPresenceType":0,"lastLocation":"","userId":7},{"userPresenceType":1,"userId":9}]}""");
        T.Check(map.Count == 3 && map[42] == Presence.InGame && map[7] == Presence.Offline && map[9] == Presence.Online,
            "presence answer read", string.Join(",", map.Select(kv => kv.Key + "=" + kv.Value)));
        T.Check(Presence.Parse("not json").Count == 0 && Presence.Parse("{}").Count == 0, "a broken answer gives nothing");
        T.Check(Presence.Label(Presence.InGame) == "In game" && Presence.Label(Presence.Offline) == "Offline", "labels");

        // Tracking changes over time.
        var tracker = new PresenceTracker();
        tracker.Update(new() { [42] = Presence.InGame }, T0);
        tracker.Update(new() { [42] = Presence.InGame }, T0.AddMinutes(1));
        tracker.Update(new() { [42] = Presence.Online }, T0.AddMinutes(2));
        tracker.Update(new() { [42] = Presence.Online }, T0.AddMinutes(4));
        var info = tracker.Get(42)!.Value;
        T.Check(info.Type == Presence.Online && info.Since == T0.AddMinutes(2) && info.LastInGameAt == T0.AddMinutes(1),
            "tracker keeps when it changed and when it was last in game", info.ToString());

        // Presence as a second check for auto-rejoin.
        var alive = new HashSet<int> { 100 };
        PresenceInfo? p = new PresenceInfo(Presence.InGame, T0.AddMinutes(2), T0.AddMinutes(10));
        var brain = new RejoinBrain();
        brain.Track(100, 42, "alt1", T0);
        T.Check(brain.Decide(T0.AddMinutes(10), alive, _ => null, _ => p).Count == 0, "presence in game: nothing to do");

        p = new PresenceInfo(Presence.Online, T0.AddMinutes(10), T0.AddMinutes(9));
        T.Check(brain.Decide(T0.AddMinutes(11), alive, _ => null, _ => p).Count == 0, "not in game for 1 minute: wait");
        var d = brain.Decide(T0.AddMinutes(13).AddSeconds(5), alive, _ => null, _ => p);
        T.Check(d.Count == 1 && d[0].Kind == RejoinBrain.Act.CloseAndRejoin, "not in game for 3 minutes (but it was before): rejoin",
            string.Join(";", d));

        var b2 = new RejoinBrain();
        b2.Track(100, 42, "alt1", T0);
        PresenceInfo? never = new PresenceInfo(Presence.Online, T0, null);
        T.Check(b2.Decide(T0.AddHours(1), alive, _ => null, _ => never).Count == 0,
            "an account Roblox never showed in game (privacy) is never closed because of presence");

        var b3 = new RejoinBrain();
        b3.Track(100, 42, "alt1", T0.AddHours(1));
        PresenceInfo? old = new PresenceInfo(Presence.Offline, T0.AddMinutes(30), T0.AddMinutes(20));
        T.Check(b3.Decide(T0.AddHours(1).AddMinutes(10), alive, _ => null, _ => old).Count == 0,
            "being in game before this window started doesn't count");
    }
}
