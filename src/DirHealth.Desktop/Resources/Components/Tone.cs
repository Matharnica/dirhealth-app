namespace DirHealth.Desktop.Components;

/// <summary>
/// Colour role of a <see cref="StatusChip"/> or of the accent stripe of a <see cref="KpiTile"/> (R1b).
/// Status (Ok/Warn/Info/Neutral) and check state (Failed/NotApplicable) come from the theme tokens in
/// Themes/Dark.xaml; the four severities only from <see cref="Core.SeverityPalette"/> (via Styles.xaml).
/// "Failed" means a check or a query did not run — deliberately violet, not red, so it never reads as
/// Critical (ADR 0002, advisor C).
/// </summary>
public enum Tone { Neutral, Ok, Warn, Info, Failed, NotApplicable, Critical, High, Medium, Low }

/// <summary>Kind of a <see cref="Banner"/>. Banners use their own background tokens, not the severity tints.</summary>
public enum BannerKind { Info, Warn, Error, Failed }

/// <summary>Resource keys per tone. Components attach them with SetResourceReference (= DynamicResource),
/// so a theme swap by ThemeManager reaches them.</summary>
internal static class ToneResources
{
    /// <summary>(text, background, accent mark) of a tone.</summary>
    public static (string Text, string Background, string Accent) For(Tone tone) => tone switch
    {
        Tone.Ok            => ("StatusOkBrush",           "StatusOkBackgroundBrush",           "StatusOkBrush"),
        Tone.Warn          => ("StatusWarnBrush",         "StatusWarnBackgroundBrush",         "StatusWarnBrush"),
        Tone.Info          => ("StatusInfoBrush",         "StatusInfoBackgroundBrush",         "StatusInfoBrush"),
        Tone.Failed        => ("StateFailedBrush",        "StateFailedBackgroundBrush",        "StateFailedBrush"),
        Tone.NotApplicable => ("StateNotApplicableBrush", "StateNotApplicableBackgroundBrush", "StateNotApplicableBrush"),
        Tone.Critical      => ("CriticalBadgeTextBrush",  "CriticalBadgeBackgroundBrush",      "CriticalSeverityBrush"),
        Tone.High          => ("HighBadgeTextBrush",      "HighBadgeBackgroundBrush",          "HighSeverityBrush"),
        Tone.Medium        => ("MediumBadgeTextBrush",    "MediumBadgeBackgroundBrush",        "MediumSeverityBrush"),
        Tone.Low           => ("LowBadgeTextBrush",       "LowBadgeBackgroundBrush",           "LowSeverityBrush"),
        _                  => ("StatusNeutralBrush",      "StatusNeutralBackgroundBrush",      "BorderBrush"),
    };

    /// <summary>(accent/icon, background) of a banner kind.</summary>
    public static (string Accent, string Background) For(BannerKind kind) => kind switch
    {
        BannerKind.Warn   => ("StatusWarnBrush",  "BannerWarnBackgroundBrush"),
        BannerKind.Error  => ("BannerErrorBrush", "BannerErrorBackgroundBrush"),
        BannerKind.Failed => ("StateFailedBrush", "BannerFailedBackgroundBrush"),
        _                 => ("StatusInfoBrush",  "BannerInfoBackgroundBrush"),
    };
}
