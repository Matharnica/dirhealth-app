using System.Globalization;
using System.Windows.Markup;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Backlog 2026-12-07: the DatePicker shows and parses its text with the culture of its
/// <c>Language</c> (WPF DateTimeHelper.GetCulture) — without one, the Windows date format ("31.01.2027",
/// "1/31/2027") appeared as soon as the field had focus, while the field showed ISO outside focus.
/// The implicit DatePicker style (Styles.xaml) sets <see cref="Language"/>: a culture whose short date
/// pattern is ISO <c>yyyy-MM-dd</c>, so the text is the same with and without focus, and a typed ISO date
/// parses. English (Sweden) first — English month names in the calendar like the rest of the UI —
/// Swedish as fallback (ISO in every Windows/ICU version). The choice is checked against the real
/// culture data at start-up, not assumed.
/// What it does NOT change: date formats anywhere else (thread culture untouched).
/// </summary>
public static class IsoDate
{
    public const string Pattern = "yyyy-MM-dd";

    internal static readonly string[] Candidates = ["en-SE", "sv-SE"];

    /// <summary>Culture name chosen for the DatePicker (first candidate with an ISO short date).</summary>
    public static string CultureName { get; } = Pick(Candidates);

    public static XmlLanguage Language { get; } = XmlLanguage.GetLanguage(CultureName);

    /// <summary>First candidate whose short date pattern is <see cref="Pattern"/>; the last one otherwise.</summary>
    internal static string Pick(IReadOnlyList<string> candidates)
    {
        foreach (var name in candidates)
        {
            try
            {
                if (CultureInfo.GetCultureInfo(name).DateTimeFormat.ShortDatePattern == Pattern) return name;
            }
            catch (CultureNotFoundException)
            {
                // culture not installed on this Windows — try the next candidate
            }
        }
        return candidates[^1];
    }
}
