using System.Text.Json;
using FluxFlow;

namespace FluxFlow.Tests;

static class UiProtocolTests
{
    const string Secret = "https://discord.com/api/webhooks/123/SECRET";

    static UiState SampleState()
    {
        var s = new Settings { WalkHunt = true, AlertWebhookProtected = Secret };
        s.Normalize();
        var t = new UiTool(false, "Off", "off");
        return new UiState("1.0", "Test", true, SettingsSchema.Export(s),
            new UiTools(t, t, t, t, t, t, t, t, t, t, t),
            new UiXp(false, 0, 0, 0, 0, 0, 0, 0, null, 0),
            new List<UiAccount> { new(1, "bob", "Bob", true, 0, "") },
            new UiLaunch(false, false), new List<UiWindow> { new(10, "bob", null) },
            new UiWalk(new List<UiMobKind>()),
            new UiRoute(new List<UiRouteSlot>(), 0, new List<UiPoint>(), new List<int>(), null, false),
            new UiUpdate(false, false, null, null, false));
    }

    public static void Run()
    {
        T.Check(UiProtocol.TryParse("{\"t\":\"set\",\"name\":\"walk.hunt\",\"value\":true}", out var m1) && m1.Type == "set" && m1.Name == "walk.hunt" && m1.Value.GetBoolean(), "set parsed");
        T.Check(UiProtocol.TryParse("{\"t\":\"do\",\"name\":\"xp.reset\"}", out var m2) && m2.Value.ValueKind == JsonValueKind.Object, "do without args gets {}");
        T.Check(UiProtocol.TryParse("{\"t\":\"ready\"}", out var m3) && m3.Type == "ready", "ready");
        foreach (string bad in new[] { "{\"t\":\"do\",\"name\":\"x\",\"args\":5}", "{\"t\":\"do\",\"name\":\"x\",\"args\":null}", "{\"t\":\"do\",\"name\":\"x\",\"args\":\"x\"}", "nope", "{}", "{\"t\":\"run\",\"name\":\"x\"}", "{\"t\":\"set\"}", "{\"t\":\"do\",\"name\":5}", "{\"t\":\"do\",\"name\":\"" + new string('a', 65) + "\"}" })
            T.Check(!UiProtocol.TryParse(bad, out _), "refused: " + bad[..Math.Min(bad.Length, 30)]);
        string json = UiProtocol.State(SampleState());
        T.Check(json.StartsWith("{\"t\":\"state\",\"state\":{") && json.Contains("\"walk.hunt\":true") && json.Contains("\"webhookSaved\":true") && json.Contains("\"recentPerHour\":"), "state is camelCase, setting names unchanged");
        T.Check(!json.Contains("SECRET") && !json.Contains("webhooks/"), "the webhook address is never in the state");
        T.Check(UiActions.All.Count == 28 && UiActions.All.Distinct().Count() == 28 && UiActions.Tools.Count == 11, "28 actions, 11 tools");
        var pusher = new StatePusher();
        T.Check(pusher.Take("a", true) == "a" && pusher.Take("a", true) == null && pusher.Take("b", false) == null && pusher.Take("b", true) == "b", "only changes, only while visible");
        pusher.Reset();
        T.Check(pusher.Take("b", true) == "b", "after a page reload the same state is sent again");
        var broker = new DialogBroker();
        var (id, answer) = broker.Open("Remove", "Remove Bob?", new[] { "Remove", "Cancel" }, "question");
        T.Check(broker.Pending.Count == 1 && !answer.IsCompleted, "a dialog waits");
        T.Check(!broker.Answer(id + 1, "Remove") && broker.Answer(id, "Remove") && answer.Result == "Remove" && broker.Pending.Count == 0, "answered once, by id");
        T.Check(!broker.Answer(id, "Cancel"), "a second answer is ignored");
        var (_, later) = broker.Open("A", "B", new[] { "OK" }, "info");
        broker.CancelAll();
        T.Check(later.IsCompleted && later.Result == "", "closing answers open dialogs with nothing");
    }
}
