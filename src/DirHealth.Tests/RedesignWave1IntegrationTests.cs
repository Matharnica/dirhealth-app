using System.IO;
using System.Xml.Linq;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Redesign wave 1 integration (R2 shell + R3 dashboard + R4 findings, design review 2026-12-06):
/// cross-cutting wiring no single lane was allowed to do.
/// - a severity tile opens Findings filtered to that severity; category/finding navigation resets it;
/// - the status bar recognises the dashboard's cached-results notice by an explicit flag, not by text;
/// - one "Run scan" in the window (the shell's), the dashboard header shows the data age only.
/// The rendered check "exactly one Run scan button" is in UiPreviewTests.KeyContent_FullyVisible_AtSupportedSizes.
/// What it does NOT check: the click on the rendered tile itself (the tile's Command binding is
/// covered by the R3 XAML tests), real AD data.
/// </summary>
[Collection(WpfUiCollection.Name)]
public class RedesignWave1IntegrationTests
{
    private static AdFinding F(string category, FindingSeverity severity, int count = 1) =>
        new() { Category = category, Title = $"Finding {category}", Severity = severity, Count = count };

    private static void WithMain(Action<MainViewModel> body) => ViewSmokeTests.OnSta(() =>
    {
        var tmp = Directory.CreateTempSubdirectory("dh-w1-").FullName;
        try { body(UiPreviewTests.BuildBareMain(tmp)); }
        finally { RedesignR2Tests.TryDelete(tmp); }
    });

    // ── 1. severity tile → filtered Findings, category/finding → filter reset ──────────

    [Fact]
    public void SeverityTile_OpensFindingsFilteredBySeverity_CategoryNavigationResetsTheFilter() => WithMain(main =>
    {
        var kerb = F("KerberoastableAccounts", FindingSeverity.High, 3);
        main.Dashboard.Findings =
        [
            F("PasswdNotReqd", FindingSeverity.Critical), kerb, F("LapsNotDeployed", FindingSeverity.High, 28),
            F("EolOperatingSystems", FindingSeverity.Medium, 4), F("InactiveUsers", FindingSeverity.Low, 5),
        ];
        main.Findings.FilterText = "stale search";   // left over from an earlier visit
        main.ShowDashboard();

        main.Dashboard.OpenSeverityCommand.Execute("High");

        Assert.Same(main.Findings, main.CurrentView);
        Assert.Equal("High", main.Findings.SeverityFilter);
        Assert.Equal("", main.Findings.FilterText);
        Assert.Null(main.Findings.SelectedFinding);
        Assert.Equal(2, main.Findings.FilteredFindings.Count);
        Assert.All(main.Findings.FilteredFindings, f => Assert.Equal(FindingSeverity.High, f.Severity));

        // then a category from the dashboard: the filter must not hide the target
        main.ShowDashboard();
        main.Dashboard.OpenCategoryCommand.Execute("EolOperatingSystems");
        Assert.Equal("All", main.Findings.SeverityFilter);
        Assert.Equal("EolOperatingSystems", main.Findings.SelectedFinding?.Category);
        Assert.Equal(5, main.Findings.FilteredFindings.Count);

        // severity again, then a single finding ("Fix first" row)
        main.Dashboard.OpenSeverityCommand.Execute("Low");
        Assert.Equal("Low", main.Findings.SeverityFilter);
        main.Dashboard.OpenFindingCommand.Execute(kerb);
        Assert.Equal("All", main.Findings.SeverityFilter);
        Assert.Same(kerb, main.Findings.SelectedFinding);
        Assert.Contains(kerb, main.Findings.FilteredFindings);
    });

    [Fact]
    public void SeverityTile_UnknownSeverity_OpensTheUnfilteredList() => WithMain(main =>
    {
        main.Dashboard.Findings = [F("PasswdNotReqd", FindingSeverity.Critical), F("InactiveUsers", FindingSeverity.Low)];
        main.Findings.SeverityFilter = "Critical";
        main.Dashboard.OpenSeverityCommand.Execute("bogus");
        Assert.Same(main.Findings, main.CurrentView);
        Assert.Equal("All", main.Findings.SeverityFilter);
        Assert.Equal(2, main.Findings.FilteredFindings.Count);
    });

    // ── 3. status bar: explicit cached flag instead of the "Last scan:" prefix ───────

    [Fact]
    public void StatusBar_CachedNotice_IsRecognisedByFlag_NotByText() => WithMain(main =>
    {
        main.Dashboard.FindingsCount = 13;
        var raised = new List<string?>();
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // a notice with a different wording is still recognised — the text is no longer the contract
        main.Dashboard.ShowCachedNotice("Results from 06.12.2026 14:03:11 — 13 finding(s)");
        Assert.True(main.Dashboard.StatusIsCachedNotice);
        Assert.Contains(nameof(MainViewModel.ShellStatus), raised);
        Assert.StartsWith("Showing cached results — 13 finding(s)", main.ShellStatus);
        Assert.DoesNotContain("06.12.2026", main.ShellStatus);

        // any later status replaces the notice and passes through unchanged
        main.Dashboard.StatusMessage = "Report saved: dirhealth.pdf (+ .meta.txt)";
        Assert.False(main.Dashboard.StatusIsCachedNotice);
        Assert.Equal("Report saved: dirhealth.pdf (+ .meta.txt)", main.ShellStatus);

        // a status that merely starts with "Last scan:" is no longer taken for the cache notice
        main.Dashboard.StatusMessage = "Last scan: whatever";
        Assert.Equal("Last scan: whatever", main.ShellStatus);
    });

    // ── 2. one Run scan; dashboard header = data age only ───────────────────────────

    [Theory]
    [InlineData("Never", "No scan yet")]
    [InlineData("", "No scan yet")]
    [InlineData("not a date", "Data from not a date")]
    public void DashboardHeader_DataAge(string stored, string expected) =>
        Assert.Equal(expected, DashboardViewModel.DataAgeFor(stored));

    [Fact]
    public void DashboardHeader_DataAge_IsRelative()
    {
        var fiveMinAgo = DateTime.Now.AddMinutes(-5).ToString("dd.MM.yyyy HH:mm:ss");
        Assert.Equal("Data from 5 min ago", DashboardViewModel.DataAgeFor(fiveMinAgo));
    }

    [Fact]
    public void DashboardXaml_HasNoOwnRunScan_AndNoStatusInTheHeader()
    {
        var doc = XDocument.Load(Path.Combine(DesktopDir(), "Views", "Dashboard", "DashboardView.xaml"));
        var commands = doc.Descendants().Attributes("Command").Select(a => a.Value).ToList();
        Assert.DoesNotContain(commands, c => c.Contains("RunScanCommand"));
        var header = doc.Descendants().Single(e => e.Name.LocalName == "PageHeader");
        Assert.Equal("{Binding DataAgeText, Mode=OneWay}", header.Attribute("Meta")?.Value);
        Assert.DoesNotContain("StatusMessage", header.ToString());
    }

    private static string DesktopDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DirHealth.Desktop")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DirHealth.Desktop");
    }
}
