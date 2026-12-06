using System.Reflection;

namespace DirHealth.Desktop.Core;

/// <summary>
/// The one source of the app version (polish P2, design re-review NH2): title bar, Settings/About,
/// update check, export metadata and PDF footers all read it from here.
/// Read from the DirHealth.Desktop assembly itself, never <c>Assembly.GetEntryAssembly()</c> — under a
/// test host (or any other host) that is someone else's assembly, which is how Settings showed "15.0.0".
/// </summary>
public static class AppInfo
{
    private static readonly Assembly Self = typeof(AppInfo).Assembly;

    /// <summary>
    /// Full build id as the SDK stamps it, e.g. "2.9.0+2692a5c…" — for the .meta.txt next to an export,
    /// where the exact build matters.
    /// </summary>
    public static string BuildVersion { get; } =
        Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion is { Length: > 0 } v
            ? v
            : NumericOf(Self.GetName().Version);

    /// <summary>
    /// The version shown to people: <see cref="BuildVersion"/> without the "+commit" part, e.g. "2.9.0"
    /// (a CI dev build: "0.0.0-dev").
    /// </summary>
    public static string Version { get; } = Display(BuildVersion);

    /// <summary>"2.9.0+2692a5c…" → "2.9.0". Shared with the PDF footers so they cannot drift.</summary>
    public static string Display(string buildVersion) => buildVersion.Split('+')[0];

    /// <summary>
    /// The comparable part of a version for the update check: "3.0.0-rc1" → 3.0.0. A dev build
    /// ("0.0.0-dev") therefore counts as 0.0.0 and every release is newer — as before.
    /// </summary>
    public static System.Version? Comparable(string version) =>
        System.Version.TryParse(Display(version).Split('-')[0], out var v) ? v : null;

    private static string NumericOf(System.Version? v) => v?.ToString(3) ?? "0.0.0";
}
