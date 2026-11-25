using System.Text.Json;

namespace FluxFlow;

// Everything the page renders, as one snapshot. Serialized camelCase by UiProtocol.Json; the Settings keys stay as written.
sealed record UiState(string Version, string Label, bool WebhookSaved, Dictionary<string, object?> Settings,
    UiTools Tools, UiXp Xp, List<UiAccount> Accounts, UiLaunch Launch, List<UiWindow> Windows,
    UiWalk Walk, UiRoute Route, UiUpdate Update);

/// <summary>Kind: "off" | "ok" | "warn" | "busy".</summary>
sealed record UiTool(bool On, string Status, string Kind);

sealed record UiTools(UiTool Afk, UiTool Fish, UiTool Attack, UiTool Walk, UiTool Xp, UiTool Stuck,
    UiTool Report, UiTool Rejoin, UiTool Saver, UiTool Multi, UiTool Protect);

sealed record UiXp(bool HasReading, long Gained, int LevelUps, double PerHour, double RecentPerHour,
    long Current, long Max, long ToNextLevel, double? NextLevelSeconds, double ElapsedSeconds);

/// <summary>Presence is -1..3 as in Presence.cs; Check is "" | "checking" | "ok" | "expired" | "error".</summary>
sealed record UiAccount(long UserId, string Username, string DisplayName, bool Selected, int Presence, string Check);

sealed record UiLaunch(bool Busy, bool Checking);

sealed record UiWindow(int Pid, string? Account, long? StartedUnixMs);

sealed record UiWalk(List<UiMobKind> Learned);

/// <summary>Stage: "known" | "learning" | "skipped".</summary>
sealed record UiMobKind(float Width, bool Warm, int Kills, double XpPerKill, double SecondsPerKill, string Stage);

sealed record UiRoute(List<UiRouteSlot> Slots, int Active, List<UiPoint> Pins, List<int> Order, UiPoint? Scan, bool Scanning);

sealed record UiRouteSlot(string Name, double PerHour, double Hours);

sealed record UiPoint(float X, float Y);

sealed record UiUpdate(bool Configured, bool Checking, string? Available, string? PageUrl, bool Installing);

/// <summary>Kind: "info" | "warn" | "question".</summary>
sealed record UiDialog(int Id, string Title, string Text, string[] Buttons, string Kind);

/// <summary>A message from the page. Type "ready" | "set" | "do"; Value is the setting value, or the action's args.</summary>
sealed record UiIn(string Type, string Name, JsonElement Value);
