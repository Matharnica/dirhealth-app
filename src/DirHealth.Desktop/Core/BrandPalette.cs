using System.Windows.Media;

namespace DirHealth.Desktop.Core;

/// <summary>
/// Single source for the brand accent (design review 2026-12-06, H9): the app (Styles.xaml via
/// x:Static) and the PDFs (<see cref="Export.PdfPageBuilder"/>) use the same blue, so app and report
/// look like one product. Counterpart of <see cref="SeverityPalette"/> for the non-severity accent.
/// Contrast (WCAG 2.x), checked by UiPolishTests.Accent_*:
///   white on Accent #2563EB = 5.2:1 · on Hover #1D4ED8 = 6.7:1 · on Pressed #1E40AF = 8.7:1
///   AccentText #60A5FA on #0F1117 = 7.4:1 · on #1A1D27 = 6.6:1 · on #1E2235 = 6.2:1
///   Accent #2563EB as a non-text mark (focus ring, underline, stripe) on #1A1D27 = 3.2:1 (≥ 3:1)
/// Accent itself is too dark for small text on the dark UI (3.0–3.7:1) — text uses AccentText.
/// </summary>
public static class BrandPalette
{
    public static readonly (byte R, byte G, byte B) AccentRgb        = ( 37,  99, 235); // #2563EB  fills, marks (= PDF accent)
    public static readonly (byte R, byte G, byte B) AccentHoverRgb   = ( 29,  78, 216); // #1D4ED8  fill on hover
    public static readonly (byte R, byte G, byte B) AccentPressedRgb = ( 30,  64, 175); // #1E40AF  fill while pressed
    public static readonly (byte R, byte G, byte B) AccentTextRgb    = ( 96, 165, 250); // #60A5FA  links and accent text on dark

    private static Color C((byte R, byte G, byte B) c) => Color.FromRgb(c.R, c.G, c.B);
    public static Color AccentColor        => C(AccentRgb);
    public static Color AccentHoverColor   => C(AccentHoverRgb);
    public static Color AccentPressedColor => C(AccentPressedRgb);
    public static Color AccentTextColor    => C(AccentTextRgb);
}
