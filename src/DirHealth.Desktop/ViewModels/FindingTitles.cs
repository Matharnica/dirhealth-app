using DirHealth.Desktop.Core.AD.Models;

namespace DirHealth.Desktop.ViewModels;

/// <summary>
/// One name per finding outside the finding card (polish P2, design re-review NM3): the catalog's short
/// title everywhere (findings list, dashboard "Fix first", changes since last scan, user detail), the
/// full title only in the card and as tooltip.
/// </summary>
public static class FindingTitles
{
    /// <summary>Short title from the catalog; the finding's own title for a rule the catalog does not know.</summary>
    public static string Short(AdFinding finding) =>
        finding.Rule?.ShortTitle is { Length: > 0 } s ? s : finding.Title;
}
