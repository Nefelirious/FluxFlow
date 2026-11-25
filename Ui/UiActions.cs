namespace FluxFlow;

/// <summary>Every action the page can ask for with a "do" message (args in the comments).</summary>
static class UiActions
{
    public const string ToolSet = "tool.set";                 // {tool, on}
    public const string AfkTest = "afk.test";
    public const string XpReset = "xp.reset";
    public const string SmartForget = "smart.forget";
    public const string RouteScan = "route.scan";
    public const string RouteOrder = "route.order";
    public const string RouteClearOrder = "route.clearOrder";
    public const string RouteClearMarkers = "route.clearMarkers";
    public const string RouteToggleStop = "route.toggleStop"; // {pin}
    public const string RouteSlot = "route.slot";             // {index}
    public const string RouteResetStats = "route.resetStats";
    public const string AccountsAdd = "accounts.add";
    public const string AccountsCheck = "accounts.check";
    public const string AccountsRemove = "accounts.remove";   // {userId}
    public const string AccountsSelect = "accounts.select";   // {userId, on}
    public const string LaunchStart = "launch.start";
    public const string LaunchCancel = "launch.cancel";
    public const string WindowsClose = "windows.close";       // {pid}
    public const string WindowsCloseAll = "windows.closeAll";
    public const string AlertsWebhook = "alerts.webhook";     // {url}
    public const string AlertsTest = "alerts.test";
    public const string ReportNow = "report.now";
    public const string UpdateCheck = "update.check";
    public const string UpdateInstall = "update.install";
    public const string FilesOpenData = "files.openData";
    public const string FilesOpenDebug = "files.openDebug";
    public const string DebugSnapshot = "debug.snapshot";
    public const string DialogAnswer = "dialog.answer";       // {id, button}

    public static IReadOnlyList<string> All { get; } = new[]
    {
        ToolSet, AfkTest, XpReset, SmartForget, RouteScan, RouteOrder, RouteClearOrder, RouteClearMarkers, RouteToggleStop,
        RouteSlot, RouteResetStats, AccountsAdd, AccountsCheck, AccountsRemove, AccountsSelect, LaunchStart, LaunchCancel,
        WindowsClose, WindowsCloseAll, AlertsWebhook, AlertsTest, ReportNow, UpdateCheck, UpdateInstall, FilesOpenData,
        FilesOpenDebug, DebugSnapshot, DialogAnswer,
    };

    public static IReadOnlyList<string> Tools { get; } = new[]
    {
        "afk", "fish", "attack", "walk", "xp", "stuck", "report", "rejoin", "saver", "multi", "protect",
    };
}
