using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Services;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.Views.Dashboard;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Story R3 (design review 2026-12-06 §3.3; K2, H7, M1, M12, N4, N10): the dashboard's presentation
/// logic — score rating, "may be lower", delta, failed-checks banner, Fix-first order, diff rows,
/// trend axis and ring geometry — plus source checks on the view (one export button, tokens only).
/// What it does NOT check: the look (02-dashboard-*.png, human review), that everything fits at
/// 1100×700 / 1280×800 (UiPreviewTests.KeyContent_FullyVisible_AtSupportedSizes), the shell wiring of
/// the severity filter (MainViewModel, not part of R3).
/// </summary>
[Collection(WpfUiCollection.Name)]
public class RedesignR3Tests
{
    // ── score: rating word, number, upper bound, delta ───────────────────────

    [Theory]
    [InlineData(100, "Good")]
    [InlineData(80,  "Good")]
    [InlineData(79,  "Fair")]
    [InlineData(60,  "Fair")]
    [InlineData(59,  "Poor")]
    [InlineData(0,   "Poor")]
    public void Rating_UsesThePdfThresholds(int score, string expected) =>
        Assert.Equal(expected, DashboardViewModel.RatingFor(score));

    [Fact]
    public void HeaderToolTip_ShowsTheScanTimeAsIsoDate()
    {
        Assert.Equal("Last scan: 2026-12-06 09:14", DashboardViewModel.IsoScanTime("06.12.2026 09:14:33"));
        Assert.Equal("No scan yet", DashboardViewModel.IsoScanTime("Never"));
    }

    [Fact]
    public void MayBeLower_OnlyForAnUpperBound_CountsTheFailedChecks()
    {
        Assert.Equal("", DashboardViewModel.MayBeLowerText(false, 3));
        Assert.Equal("May be lower — 1 check could not run.", DashboardViewModel.MayBeLowerText(true, 1));
        Assert.Equal("May be lower — 2 checks could not run.", DashboardViewModel.MayBeLowerText(true, 2));
        Assert.Equal("May be lower — some checks could not run.", DashboardViewModel.MayBeLowerText(true, 0));
    }

    [Fact]
    public void Delta_AgainstThePreviousScan_NotAcrossAFormulaChange()
    {
        var t = DateTime.UtcNow;
        ScoreEntry E(int s, int f = 6) => new(t, s, f);
        Assert.Equal("", DashboardViewModel.DeltaTextFor([]));
        Assert.Equal("", DashboardViewModel.DeltaTextFor([E(40)]));
        Assert.Equal("▲ +3 since last scan", DashboardViewModel.DeltaTextFor([E(40), E(43)]));
        Assert.Equal("▼ −4 since last scan", DashboardViewModel.DeltaTextFor([E(41), E(37)]));
        Assert.Equal("No change since last scan", DashboardViewModel.DeltaTextFor([E(41), E(41)]));
        Assert.Equal("New score formula — not comparable", DashboardViewModel.DeltaTextFor([E(60, 5), E(41, 6)]));
    }

    [Fact]
    public void FailedBanner_OneSentence_NotTheCriticalRed()
    {
        Assert.Equal("", DashboardViewModel.FailedTitleFor(0));
        Assert.Equal("1 check could not run — the score may be lower.", DashboardViewModel.FailedTitleFor(1));
        Assert.Equal("3 checks could not run — the score may be lower.", DashboardViewModel.FailedTitleFor(3));
        var xaml = ViewXaml();
        Assert.Matches(@"<comp:Banner x:Name=""FailedBanner"" Kind=""Failed""", xaml);
        Assert.Single(Regex.Matches(xaml, @"<comp:Banner[^>]*Kind=""Failed"""));
    }

    // ── Fix first ────────────────────────────────────────────────────────────

    [Fact]
    public void FixFirst_LargestScoreGainFirst_ExceptedLast_NothingDropped()
    {
        var small    = F("A", FindingSeverity.Critical, 1);
        var big      = F("B", FindingSeverity.High, 28);
        var none     = F("C", FindingSeverity.Medium, 5);
        var excepted = F("D", FindingSeverity.Critical, 2, acknowledged: true);
        var score = Score(("A", 8), ("B", 12), ("D", 20));

        var rows = DashboardViewModel.FixFirstOf([small, none, excepted, big], score);

        Assert.Equal(["B", "A", "C", "D"], rows.Select(r => r.Finding.Category));
        Assert.Equal([12, 8, 0, 0], rows.Select(r => r.Points));   // excepted: no points shown
        Assert.Equal("+12 pts", rows[0].PointsText);
        Assert.Equal("", rows[2].PointsText);
        Assert.Equal("28 objects", rows[0].ObjectsText);
        Assert.Equal("1 object", rows[1].ObjectsText);
        Assert.Equal(Tone.High, rows[0].SeverityTone);
        Assert.Contains("12 points", rows[0].ToolTipText);
    }

    [Fact]
    public void FixFirst_WithoutScore_FallsBackToSeverity()
    {
        var rows = DashboardViewModel.FixFirstOf(
            [F("L", FindingSeverity.Low, 9), F("C", FindingSeverity.Critical, 1), F("H", FindingSeverity.High, 3)], null);
        Assert.Equal(["C", "H", "L"], rows.Select(r => r.Finding.Category));
    }

    // ── changes since last scan (M12) ────────────────────────────────────────

    [Fact]
    public void DiffRows_NewChangedResolved_WithChipsAndOpenTarget()
    {
        var current = new List<AdFinding> { F("N", FindingSeverity.High, 2), F("C", FindingSeverity.Low, 9) };
        var diff = new ScanDiff
        {
            ScoreDelta       = -4,
            NewFindings      = [F("N", FindingSeverity.High, 2)],
            ChangedFindings  = [new ScanChange(F("C", FindingSeverity.Low, 9), +4), new ScanChange(F("X", FindingSeverity.Low, 1), -3)],
            ResolvedFindings = [F("R", FindingSeverity.Medium, 0)],
        };

        var rows = DashboardViewModel.DiffRowsOf(diff, current);

        Assert.Equal(["New", "Changed", "Changed", "Resolved"], rows.Select(r => r.Kind));
        Assert.Equal([Tone.Warn, Tone.Info, Tone.Info, Tone.Ok], rows.Select(r => r.KindTone));
        Assert.Equal("+4 objects", rows[1].DeltaText);
        Assert.Equal(Tone.Warn, rows[1].DeltaTone);
        Assert.Equal("−3 objects", rows[2].DeltaText);
        Assert.Equal(Tone.Ok, rows[2].DeltaTone);
        Assert.Same(current[0], rows[0].Finding);   // opens the finding of the current scan
        Assert.False(rows[2].CanOpen);               // no longer in the current scan
        Assert.False(rows[3].CanOpen);               // resolved: nothing to open
        Assert.False(rows[0].HasDelta);
        Assert.Empty(DashboardViewModel.DiffRowsOf(null, current));
    }

    [Fact]
    public void DiffScore_SaysNotComparableAcrossAFormulaChange()
    {
        Assert.Equal("", DashboardViewModel.DiffScoreTextFor(null));
        Assert.Equal("Score ▼ −4", DashboardViewModel.DiffScoreTextFor(new ScanDiff { ScoreDelta = -4 }));
        Assert.Equal("Score ▲ +2", DashboardViewModel.DiffScoreTextFor(new ScanDiff { ScoreDelta = 2 }));
        Assert.Equal("Score unchanged", DashboardViewModel.DiffScoreTextFor(new ScanDiff()));
        Assert.Equal("Score: new formula — not comparable",
            DashboardViewModel.DiffScoreTextFor(new ScanDiff { ScoreComparable = false }));
    }

    // ── trend chart (N10) and ring ───────────────────────────────────────────

    [Theory]
    [InlineData(new[] { 29, 31, 41, 37 }, 20, 50)]
    [InlineData(new[] { 37, 37 },         30, 45)]
    [InlineData(new[] { 98, 100 },        90, 100)]
    [InlineData(new[] { 0, 2 },           0, 10)]
    public void TrendAxis_OnTheDataRange_NotZeroToHundred(int[] scores, int min, int max) =>
        Assert.Equal((min, max), DashboardView.AxisRange(scores));

    [Fact]
    public void Trend_FormulaChange_StartsANewSegmentWithABreakMarker()
    {
        var t = DateTime.UtcNow;
        var history = new List<ScoreEntry> { new(t, 60, 5), new(t, 62, 5), new(t, 40, 6), new(t, 41, 6), new(t, 37, 6) };

        var layout = DashboardView.LayoutTrend(history, 200, 56);

        Assert.Equal(2, layout.Segments.Count);
        Assert.Equal([2, 3], layout.Segments.Select(s => s.Count));
        var brk = Assert.Single(layout.Breaks);
        Assert.InRange(brk, layout.Points[1].X, layout.Points[2].X);
        // higher score = higher on screen; everything inside the canvas, right of the axis labels
        Assert.True(layout.Points[1].Y < layout.Points[4].Y);
        Assert.All(layout.Points, p => Assert.InRange(p.X, DashboardView.AxisWidth, 200));
        Assert.All(layout.Points, p => Assert.InRange(p.Y, 0, 56));
    }

    [Fact]
    public void Ring_ArcFollowsTheScore()
    {
        Assert.True(DashboardView.RingArc(0, 108, 9).IsEmpty());
        Assert.IsType<EllipseGeometry>(DashboardView.RingArc(1, 108, 9));
        var half = DashboardView.RingArc(0.5, 108, 9).Bounds;   // 12 → 6 o'clock clockwise: right half
        Assert.Equal(54, half.Left, 1);
        Assert.Equal(108 - 4.5, half.Right, 1);
        var quarter = DashboardView.RingArc(0.25, 108, 9).Bounds;
        Assert.Equal(54, quarter.Bottom, 1);
    }

    // ── commands ─────────────────────────────────────────────────────────────

    [Fact]
    public void SeverityTile_OpensFindingsFilteredBySeverity_FallsBackToTheList() => ViewSmokeTests.OnSta(() =>
    {
        var tmp = Directory.CreateTempSubdirectory("dh-r3-").FullName;
        try
        {
            var vm = new DashboardViewModel(new AdScanner(new AdConnector()), new ExceptionStore(Path.Combine(tmp, "ex.json")),
                                            new ScoreHistoryStore(Path.Combine(tmp, "h.json")));
            string? category = null, severity = null;
            vm.NavigateToCategory = c => category = c;
            vm.OpenSeverityCommand.Execute("High");
            Assert.Equal("", category);                  // not wired: the unfiltered list, as before
            vm.NavigateToSeverity = s => severity = s;
            vm.OpenSeverityCommand.Execute("Medium");
            Assert.Equal("Medium", severity);

            Assert.Equal("Show checks", vm.FailedChecksActionText);
            vm.Checks = [new CheckResult("ExpiredPasswords", "DH-USR-003", CheckStatus.Failed, "LDAP timeout", 0)];
            Assert.Equal("1 check could not run — the score may be lower.", vm.FailedChecksTitle);
            vm.ToggleFailedChecksCommand.Execute(null);
            Assert.Equal("Hide checks", vm.FailedChecksActionText);
            Assert.True(vm.ShowFailedCheckDetails);
            Assert.Equal("DH-USR-003", Assert.Single(vm.FailedChecks).RuleId);
            Assert.StartsWith("Their issues are missing", vm.FailedChecksDetail);   // polish P2: reworded banner

            vm.Findings = [F("A", FindingSeverity.High, 2), F("B", FindingSeverity.High, 1, acknowledged: true), F("C", FindingSeverity.Low, 1)];
            Assert.Equal(["Critical", "High", "Medium", "Low"], vm.SeverityTiles.Select(t => t.Severity));
            Assert.Equal([0, 1, 0, 1], vm.SeverityTiles.Select(t => t.Count));   // open findings only
            Assert.Equal("High findings", vm.SeverityTiles[1].AccessibleName);
            Assert.Equal(Tone.Critical, vm.SeverityTiles[0].Accent);

            Assert.Equal("Details", vm.DiffActionText);
            vm.ToggleDiffCommand.Execute(null);
            Assert.True(vm.ShowDiffDetails);
            Assert.StartsWith("Run a scan first", vm.ExportHint);   // M1: why the export is disabled
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
        }
    });

    // ── view source: one export button, tokens only ──────────────────────────

    [Fact]
    public void Exports_InOneSplitButton_AllFourReachable()
    {
        var xaml = ViewXaml();
        Assert.Single(Regex.Matches(xaml, @"<comp:SplitButton\s"));
        Assert.Contains(@"Command=""{Binding ExportFullReportCommand}""", xaml);
        foreach (var cmd in new[] { "ExportFullReportCommand", "ExportWorklistCommand", "ExportWorkbookCommand", "ExportScanJsonCommand" })
            Assert.Matches($@"<MenuItem [^>]*Command=""\{{Binding {cmd}\}}""", xaml);
        // no export buttons left outside the split button
        Assert.DoesNotMatch(@"<Button [^>]*Command=""\{Binding Export", xaml);
    }

    [Fact]
    public void DashboardXaml_NoHexColours_NoFontBelow11()
    {
        foreach (var file in new[] { "DashboardView.xaml", "ReportExportDialog.xaml" })
        {
            var xaml = ViewXaml(file);
            Assert.DoesNotMatch(@"""#[0-9A-Fa-f]{3,8}""", xaml);
            foreach (Match m in Regex.Matches(xaml, @"FontSize=""(\d+)"""))
                Assert.True(int.Parse(m.Groups[1].Value) >= 11, $"{file}: FontSize {m.Groups[1].Value}");
        }
    }

    [Fact]
    public void ReportDialog_PlainRadioButtons_NotSegmented()
    {
        var xaml = ViewXaml("ReportExportDialog.xaml");
        Assert.Equal(2, Regex.Matches(xaml, @"<RadioButton ").Count);
        Assert.DoesNotMatch(@"<RadioButton [^>]*Style=", xaml);   // the implicit plain radio look
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static AdFinding F(string category, FindingSeverity severity, int count, bool acknowledged = false) =>
        new() { Category = category, Title = $"Finding {category}", Severity = severity, Count = count, IsAcknowledged = acknowledged };

    private static ScoreResult Score(params (string Category, int Points)[] rules) =>
        new(40, true, false, 10, 10, 1.0, rules.Select(r => new RuleScore(r.Category, "DH-" + r.Category, 1, 1, r.Points, r.Points)).ToList());

    private static string ViewXaml(string file = "DashboardView.xaml")
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "DirHealth.Desktop"))) d = d.Parent;
        var root = d?.FullName ?? throw new DirectoryNotFoundException("repo root");
        return File.ReadAllText(Path.Combine(root, "src", "DirHealth.Desktop", "Views", "Dashboard", file));
    }
}
