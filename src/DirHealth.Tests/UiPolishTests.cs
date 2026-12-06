using System.Globalization;
using System.Xml.Linq;
using DirHealth.Desktop;
using DirHealth.Desktop.Core;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// UI polish for the first impression (review 2026-11-16, package 4): dashboard order and tiles,
/// severity badge contrast, Password Report error state, readable rule names, and two layout
/// guards read from the XAML (sidebar scrolls, title/subtitle not in one Grid cell).
/// What this does NOT check: how anything looks when rendered (no Windows rendering in these
/// tests — ViewSmokeTests only builds the views), and real AD loads.
/// </summary>
public class UiPolishTests
{
    // ── G3: dashboard lists the most severe findings first ───────────────────
    [Fact]
    public void Dashboard_SortsBySeverity_ThenByCount()
    {
        var findings = new List<AdFinding>
        {
            new() { Title = "Inactive users",   Severity = FindingSeverity.Low,      Count = 300 },
            new() { Title = "Weak policy",      Severity = FindingSeverity.Medium,   Count = 1 },
            new() { Title = "DCSync rights",    Severity = FindingSeverity.Critical, Count = 2 },
            new() { Title = "Kerberoastable",   Severity = FindingSeverity.High,     Count = 4 },
            new() { Title = "Unconstrained",    Severity = FindingSeverity.Critical, Count = 9 },
            new() { Title = "Pwd never expires",Severity = FindingSeverity.Medium,   Count = 40 },
        };

        var sorted = DashboardViewModel.SortBySeverity(findings).Select(f => f.Title).ToList();

        Assert.Equal(
            new[] { "Unconstrained", "DCSync rights", "Kerberoastable", "Pwd never expires", "Weak policy", "Inactive users" },
            sorted);
        Assert.Equal("Inactive users", findings[0].Title);   // the scan order itself is untouched (exports, cache)
    }

    [Fact]
    public void Dashboard_SeverityTiles_CountOpenFindingsOnly()
    {
        var findings = new List<AdFinding>
        {
            new() { Severity = FindingSeverity.Critical },
            new() { Severity = FindingSeverity.Critical, IsAcknowledged = true },   // fully excepted
            new() { Severity = FindingSeverity.High },
            new() { Severity = FindingSeverity.Low },
        };
        Assert.Equal(1, DashboardViewModel.CountOpen(findings, FindingSeverity.Critical));
        Assert.Equal(1, DashboardViewModel.CountOpen(findings, FindingSeverity.High));
        Assert.Equal(0, DashboardViewModel.CountOpen(findings, FindingSeverity.Medium));
        Assert.Equal(1, DashboardViewModel.CountOpen(findings, FindingSeverity.Low));
    }

    // ── G2: the "points if fixed" list is capped ─────────────────────────────
    [Theory]
    [InlineData(0, "")]
    [InlineData(5, "")]
    [InlineData(6, "+ 1 more rule in Findings")]
    [InlineData(12, "+ 7 more rules in Findings")]
    public void Dashboard_BreakdownMoreText(int total, string expected)
    {
        Assert.Equal(5, DashboardViewModel.BreakdownRows);
        Assert.Equal(expected, DashboardViewModel.MoreText(total));
    }

    // ── Q6: Password Report never shows the green "nothing expiring" after a failure ──
    [Fact]
    public async Task PasswordReport_LoadFailure_ShowsErrorNotEmpty()
    {
        var vm = new PasswordReportViewModel(null!, _ => throw new InvalidOperationException("LDAP server unavailable"));

        await vm.LoadAsync();

        Assert.True(vm.HasError);
        Assert.Contains("LDAP server unavailable", vm.ErrorMessage);
        Assert.False(vm.ShowEmptyState);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task PasswordReport_BeforeLoad_NotEmpty_AfterEmptyLoad_Empty()
    {
        var vm = new PasswordReportViewModel(null!, _ => Task.FromResult(new List<AdUser>()));
        Assert.False(vm.ShowEmptyState);   // nothing loaded yet — no "✓"

        await vm.LoadAsync();

        Assert.True(vm.ShowEmptyState);
        Assert.False(vm.HasError);
        Assert.Contains("30 days", vm.EmptyMessage);
    }

    [Fact]
    public async Task PasswordReport_LoadWithUsers_NeitherEmptyNorError()
    {
        var vm = new PasswordReportViewModel(null!, _ => Task.FromResult(new List<AdUser> { new() { SamAccountName = "a" } }));
        await vm.LoadAsync();
        Assert.Equal(1, vm.UserCount);
        Assert.False(vm.ShowEmptyState);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task PasswordReport_RetryAfterError_ClearsError()
    {
        bool fail = true;
        var vm = new PasswordReportViewModel(null!, _ => fail
            ? throw new InvalidOperationException("boom")
            : Task.FromResult(new List<AdUser>()));
        await vm.LoadAsync();
        fail = false;
        await vm.LoadAsync();
        Assert.False(vm.HasError);
        Assert.True(vm.ShowEmptyState);
    }

    // ── Q1/Q2: severity badge colours from the palette, readable and distinct ──
    public static IEnumerable<object[]> Severities() =>
        Enum.GetValues<FindingSeverity>().Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(Severities))]
    public void SeverityBadge_TextContrast_AtLeastWcagAA(FindingSeverity s)
    {
        var ratio = Contrast(SeverityPalette.BadgeTextRgb(s), SeverityPalette.BadgeBackgroundRgb(s));
        Assert.True(ratio >= 4.5, $"{s}: {ratio:F2}:1 < 4.5:1");
    }

    [Fact]
    public void SeverityBadge_AllFourDistinct()
    {
        var all = Enum.GetValues<FindingSeverity>();
        Assert.Equal(4, all.Length);
        Assert.Equal(4, all.Select(SeverityPalette.BadgeBackgroundRgb).Distinct().Count());
        Assert.Equal(4, all.Select(SeverityPalette.BadgeTextRgb).Distinct().Count());
        Assert.Equal(4, all.Select(SeverityPalette.Rgb).Distinct().Count());
    }

    // Accents are stripes/markers (non-text): WCAG 1.4.11 asks 3:1 against the surface they sit on.
    // Surface #1A1D27 = SurfaceColor in Resources/Themes/Dark.xaml.
    [Theory]
    [MemberData(nameof(Severities))]
    public void SeverityAccent_NonTextContrast_OnSurface(FindingSeverity s)
    {
        var ratio = Contrast(SeverityPalette.Rgb(s), (0x1A, 0x1D, 0x27));
        Assert.True(ratio >= 3.0, $"{s}: {ratio:F2}:1 < 3:1");
    }

    [Fact]
    public void Contrast_Formula_MatchesKnownValues()
    {
        // Self-test of the helper: black/white = 21:1, equal colours = 1:1
        Assert.Equal(21.0, Contrast((0, 0, 0), (255, 255, 255)), 2);
        Assert.Equal(1.0, Contrast((10, 20, 30), (10, 20, 30)), 6);
    }

    // A9: severity colour is chosen only by the shared styles in Styles.xaml, never per view
    [Fact]
    public void Views_HaveNoOwnSeverityColourTriggers()
    {
        var hits = Directory.EnumerateFiles(Path.Combine(DesktopDir(), "Views"), "*.xaml", SearchOption.AllDirectories)
            .Append(Path.Combine(DesktopDir(), "MainWindow.xaml"))
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, i, l)))
            .Where(x => x.l.Contains("DataTrigger Binding=\"{Binding Severity}\""))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        Assert.True(hits.Count == 0, string.Join(", ", hits));
    }

    // ── Item 9: readable rule names in the UI, one splitting rule (ScanDiffCalculator) ──
    [Theory]
    [InlineData("PasswordNeverExpires", "Password Never Expires")]
    [InlineData("PreWindows2000Access", "Pre Windows 2000 Access")]
    [InlineData("", "")]
    public void ReadableCategoryConverter_SplitsKey(string key, string expected)
    {
        var c = new ReadableCategoryConverter();
        Assert.Equal(expected, c.Convert(key, typeof(string), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ReadableCategoryConverter_NonString_IsEmpty()
    {
        Assert.Equal("", new ReadableCategoryConverter().Convert(null!, typeof(string), null!, CultureInfo.InvariantCulture));
    }

    // ── G1: the sidebar scrolls, Settings stays outside the scroll area ──────
    [Fact]
    public void Sidebar_NavigationScrolls_SettingsPinned()
    {
        var doc = XDocument.Load(Path.Combine(DesktopDir(), "MainWindow.xaml"));
        XElement NavButton(string command) => doc.Descendants()
            .Single(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Command") == $"{{Binding {command}}}");
        bool InScrollViewer(XElement e) => e.Ancestors().Any(a => a.Name.LocalName == "ScrollViewer");

        Assert.True(InScrollViewer(NavButton("ShowDashboardCommand")));
        Assert.True(InScrollViewer(NavButton("ShowDataQualityCommand")));
        Assert.False(InScrollViewer(NavButton("ShowSettingsCommand")));
    }

    // ── Q4: no title/subtitle pair stacked into the same Grid cell ───────────
    // Catches the pattern that overlapped in five views: two TextBlocks, same Grid row/column,
    // one pushed down with VerticalAlignment="Bottom".
    [Fact]
    public void Views_NoTextBlocksOverlappingInOneGridCell()
    {
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(DesktopDir(), "Views"), "*.xaml", SearchOption.AllDirectories))
        {
            var doc = XDocument.Load(file);
            foreach (var grid in doc.Descendants().Where(e => e.Name.LocalName == "Grid"))
            {
                var cells = grid.Elements()
                    .Where(e => e.Name.LocalName == "TextBlock")
                    .GroupBy(e => ((string?)e.Attribute("Grid.Row") ?? "0") + "/" + ((string?)e.Attribute("Grid.Column") ?? "0"));
                foreach (var cell in cells.Where(c => c.Count() > 1))
                    if (cell.Any(t => (string?)t.Attribute("VerticalAlignment") == "Bottom"))
                        hits.Add($"{Path.GetFileName(file)} cell {cell.Key}");
            }
        }
        Assert.True(hits.Count == 0, string.Join(", ", hits));
    }

    // ── K3 (design review 2026-12-06): dark tabs everywhere, one table look ──
    [Fact]
    public void Styles_HaveImplicitTabStyles()
    {
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var implicitTargets = XDocument.Load(Path.Combine(DesktopDir(), "Resources", "Styles.xaml"))
            .Root!.Elements().Where(e => e.Name.LocalName == "Style" && e.Attribute(x + "Key") is null)
            .Select(e => (string?)e.Attribute("TargetType")).ToList();
        Assert.Contains("TabControl", implicitTargets);
        Assert.Contains("TabItem", implicitTargets);
    }

    // System ListViews looked different from every other table (18 px rows, own header)
    [Fact]
    public void Views_UseNoListView_TablesShareTheDataTableLook()
    {
        var hits = Directory.EnumerateFiles(Path.Combine(DesktopDir(), "Views"), "*.xaml", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("<ListView", StringComparison.Ordinal))
            .Select(Path.GetFileName).ToList();
        Assert.True(hits.Count == 0, string.Join(", ", hits));
    }

    // ── H9/H5 (design review 2026-12-06): one accent for app and PDF, readable accent text ──
    private static readonly (byte R, byte G, byte B) White = (255, 255, 255);

    [Fact]
    public void Accent_IsThePdfBlue()
    {
        Assert.Equal(((byte)0x25, (byte)0x63, (byte)0xEB), BrandPalette.AccentRgb);
        var pdf = DirHealth.Desktop.Core.Export.PdfPageBuilder.ColAccent;
        Assert.Equal(BrandPalette.AccentRgb.R, (byte)pdf.R);
        Assert.Equal(BrandPalette.AccentRgb.G, (byte)pdf.G);
        Assert.Equal(BrandPalette.AccentRgb.B, (byte)pdf.B);
    }

    [Fact]
    public void Accent_Fills_CarryWhiteText_AtLeastWcagAA()
    {
        foreach (var fill in new[] { BrandPalette.AccentRgb, BrandPalette.AccentHoverRgb, BrandPalette.AccentPressedRgb })
            Assert.True(Contrast(White, fill) >= 4.5, $"white on {fill}: {Contrast(White, fill):0.00}");
    }

    // Every dark background the accent text sits on (Dark.xaml): ≥ 4.5:1 for small text,
    // and the accent fill as a non-text mark (focus ring, tab underline) ≥ 3:1
    [Theory]
    [InlineData("BackgroundColor")]
    [InlineData("SurfaceColor")]
    [InlineData("NavHoverColor")]
    [InlineData("SidebarBottomColor")]
    public void Accent_Text_And_Marks_Contrast_OnDarkBackgrounds(string key)
    {
        var bg = DarkColor(key);
        Assert.True(Contrast(BrandPalette.AccentTextRgb, bg) >= 4.5, $"AccentText on {key}: {Contrast(BrandPalette.AccentTextRgb, bg):0.00}");
        Assert.True(Contrast(BrandPalette.AccentRgb, bg) >= 3.0, $"Accent mark on {key}: {Contrast(BrandPalette.AccentRgb, bg):0.00}");
    }

    // The old indigo must not come back as a hard-coded value; accents go through BrandPalette/Styles
    [Fact]
    public void Sources_HaveNoHardCodedIndigoAccent()
    {
        string[] indigo = ["6366F1", "818CF8", "4F46E5", "99, 102, 241"];
        var hits = Directory.EnumerateFiles(DesktopDir(), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".xaml") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.EndsWith("Light.xaml"))                       // Light theme is parked (not reachable)
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, i, l)))
            .Where(x => indigo.Any(v => x.l.Contains(v, StringComparison.OrdinalIgnoreCase)))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        Assert.True(hits.Count == 0, string.Join(", ", hits));
    }

    // ── R1a (design review 2026-12-06 §3.1, advisor C): every token pair, read from Dark.xaml ──
    // Names without a Dark.xaml key: "AccentText" / "Accent" (BrandPalette).
    // What these do NOT check: whether a view actually uses the right token (UiPreviewTests' PNGs,
    // human review), disabled text (exempt in WCAG), anti-aliasing at small sizes.
    private static readonly string[] Surfaces =
        ["BackgroundColor", "SurfaceColor", "NavHoverColor", "SidebarBottomColor", "InputBackgroundColor"];

    // status/state/banner foreground → its own background
    private static readonly (string Fg, string Bg)[] StatusPairs =
    [
        ("StatusOkColor",           "StatusOkBackgroundColor"),
        ("StatusWarnColor",         "StatusWarnBackgroundColor"),
        ("StatusInfoColor",         "StatusInfoBackgroundColor"),
        ("StatusNeutralColor",      "StatusNeutralBackgroundColor"),
        ("StateFailedColor",        "StateFailedBackgroundColor"),
        ("StateNotApplicableColor", "StateNotApplicableBackgroundColor"),
        ("BannerErrorColor",        "BannerErrorBackgroundColor"),
    ];

    public static IEnumerable<object[]> TextPairs()
    {
        foreach (var text in new[] { "TextPrimaryColor", "TextSecondaryColor", "TextMutedColor", "AccentText" })
            foreach (var s in Surfaces) yield return [text, s];
        // selected rows carry primary/secondary/link text — muted is not used there (documented in Dark.xaml)
        foreach (var text in new[] { "TextPrimaryColor", "TextSecondaryColor", "AccentText" })
            yield return [text, "SelectedBackgroundColor"];
        foreach (var (fg, bg) in StatusPairs)
        {
            foreach (var s in new[] { "BackgroundColor", "SurfaceColor", "NavHoverColor", bg }) yield return [fg, s];
            yield return ["TextPrimaryColor", bg];
        }
    }

    public static IEnumerable<object[]> BoundaryPairs()
    {
        foreach (var s in Surfaces)
        {
            yield return ["InputBorderColor", s];    // border.input — WCAG 1.4.11
            yield return ["InputErrorColor", s];
            yield return ["AccentText", s];          // focus ring
        }
        yield return ["AccentText", "SelectedBackgroundColor"];
        yield return ["Accent", "InputBackgroundColor"];   // checked box / radio fill
    }

    [Theory]
    [MemberData(nameof(TextPairs))]
    public void Tokens_Text_ContrastAtLeastWcagAA(string fg, string bg)
    {
        var ratio = Contrast(Token(fg), Token(bg));
        Assert.True(ratio >= 4.5, $"{fg} on {bg}: {ratio:0.00}:1 < 4.5:1");
    }

    [Theory]
    [MemberData(nameof(BoundaryPairs))]
    public void Tokens_UiBoundary_ContrastAtLeast3(string fg, string bg)
    {
        var ratio = Contrast(Token(fg), Token(bg));
        Assert.True(ratio >= 3.0, $"{fg} on {bg}: {ratio:0.00}:1 < 3:1");
    }

    // A status/state colour must not be mistaken for a severity (advisor C: warn amber vs High was
    // ΔE ≈ 18). ΔE76 in CIELAB ≥ 20 against every severity accent from SeverityPalette.
    [Fact]
    public void Tokens_StatusAndState_StayAwayFromSeverity()
    {
        var problems = new List<string>();
        foreach (var (fg, _) in StatusPairs.Where(p => !p.Fg.StartsWith("Banner")))
            foreach (var s in Enum.GetValues<FindingSeverity>())
            {
                var d = DeltaE(Token(fg), SeverityPalette.Rgb(s));
                if (d < 20) problems.Add($"{fg} vs {s}: ΔE {d:0.0}");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // Banner and chip backgrounds are their own tints, not the severity badge tints (§3.1 had them equal)
    [Fact]
    public void Tokens_StatusBackgrounds_DifferFromSeverityTints()
    {
        var problems = new List<string>();
        foreach (var (_, bg) in StatusPairs)
            foreach (var s in Enum.GetValues<FindingSeverity>())
            {
                var d = DeltaE(Token(bg), SeverityPalette.BadgeBackgroundRgb(s));
                if (d < 10) problems.Add($"{bg} vs {s} badge: ΔE {d:0.0}");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Tokens_StatusColours_DistinctFromEachOther()
    {
        string[] coloured = ["StatusOkColor", "StatusWarnColor", "StatusInfoColor", "StateFailedColor"];
        foreach (var a in coloured)
            foreach (var b in coloured.Where(b => string.CompareOrdinal(a, b) < 0))
                Assert.True(DeltaE(Token(a), Token(b)) >= 20, $"{a} vs {b}: ΔE {DeltaE(Token(a), Token(b)):0.0}");
        Assert.True(DeltaE(Token("StatusNeutralColor"), Token("StateNotApplicableColor")) >= 10);
        // selected must be told apart from hover (advisor C: both used NavHover)
        Assert.True(DeltaE(Token("SelectedBackgroundColor"), Token("NavHoverColor")) >= 15);
    }

    // Self-test of ΔE: identical = 0, black/white = 100 (L* only)
    [Fact]
    public void DeltaE_Formula_MatchesKnownValues()
    {
        Assert.Equal(0.0, DeltaE((12, 34, 56), (12, 34, 56)), 6);
        Assert.Equal(100.0, DeltaE((0, 0, 0), (255, 255, 255)), 0);
    }

    private static (byte R, byte G, byte B) Token(string key) => key switch
    {
        "AccentText" => BrandPalette.AccentTextRgb,
        "Accent"     => BrandPalette.AccentRgb,
        _            => DarkColor(key),
    };

    /// <summary>CIE76 colour difference (CIELAB, D65) of two sRGB colours.</summary>
    private static double DeltaE((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        var (l1, a1, b1) = Lab(a);
        var (l2, a2, b2) = Lab(b);
        return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
    }

    private static (double L, double A, double B) Lab((byte R, byte G, byte B) c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
        double y =  0.2126 * r + 0.7152 * g + 0.0722 * b;
        double z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        return (116 * F(y) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
    }

    private static (byte R, byte G, byte B) DarkColor(string key)
    {
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var hex = XDocument.Load(Path.Combine(DesktopDir(), "Resources", "Themes", "Dark.xaml"))
            .Root!.Elements().Single(e => e.Name.LocalName == "Color" && (string?)e.Attribute(x + "Key") == key).Value.Trim().TrimStart('#');
        return (Convert.ToByte(hex[0..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    /// <summary>WCAG 2.x contrast ratio of two sRGB colours (1 … 21).</summary>
    internal static double Contrast((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((byte R, byte G, byte B) c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static string DesktopDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DirHealth.Desktop")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DirHealth.Desktop");
    }
}
