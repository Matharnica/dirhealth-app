using System.Globalization;

namespace DirHealth.Desktop.ViewModels;

/// <summary>
/// Data state line of a list page header (R5, design review M9): "48 users · read 2026-12-06 14:02".
/// Pure, tested in RedesignR5Tests.
/// </summary>
public static class ListDataState
{
    /// <param name="loadedAt">Local time of the last successful load; DateTime.MinValue = unknown.</param>
    public static string Describe(int count, string noun, DateTime loadedAt)
    {
        var what = $"{count.ToString("N0", CultureInfo.InvariantCulture)} {noun}{(count == 1 ? "" : "s")}";
        return loadedAt == DateTime.MinValue
            ? what
            : $"{what} · read {loadedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";
    }
}
