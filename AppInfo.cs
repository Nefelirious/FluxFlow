using System.Reflection;

namespace FluxFlow;

/// <summary>
/// The app's version number, shown in the window title and the sidebar.
/// It is set in ONE place: the &lt;Version&gt; line in FluxFlow.csproj. Change it there when you make a new release.
/// </summary>
static class AppInfo
{
    public static Version Version { get; } = typeof(AppInfo).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);

    /// <summary>The version as people see it: "V1", "V1.1", "V1.2.3". Trailing zeros are left out.</summary>
    public static string Label { get; } = MakeLabel(Version);

    public static string MakeLabel(Version v)
    {
        int minor = Math.Max(0, v.Minor);
        int patch = Math.Max(0, v.Build);

        string label = "V" + v.Major;
        if (minor > 0 || patch > 0) label += "." + minor;
        if (patch > 0) label += "." + patch;
        return label;
    }
}
