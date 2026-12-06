using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Polish P1 (design re-review 2026-12-06 §4, top 5 #1): window minimum 960×560, list/detail pages open
/// the detail over the list below ~1210 px window width (ResponsiveLayout.OverlayBelowWidth = 950 px page
/// width), KPI tiles turn compact below 760 px window height, the dashboard's severity tiles go 2 × 2 on a
/// narrow tile row. Unit part here; layout guards in the UiPreviewTests part below.
/// What it does NOT check: real Esc key input (needs a PresentationSource — Esc runs the same BackToList
/// as the "Back" button, which is tested), real DPI scaling, hover, and how it looks (human review of the
/// ui-previews PNGs, 1093×574 and 960×560 are rendered for every view).
/// </summary>
[Collection(WpfUiCollection.Name)]
public sealed class PolishResponsiveTests
{
    [Theory]
    [InlineData(0, false)]      // not laid out yet → side by side (the XAML default)
    [InlineData(702, true)]     // 960 px window
    [InlineData(842, true)]     // 1100 px window
    [InlineData(949.5, true)]
    [InlineData(950, false)]
    [InlineData(1022, false)]   // 1280 px window
    public void OverlayWidth_Threshold(double pageWidth, bool overlay) =>
        Assert.Equal(overlay, ResponsiveLayout.IsOverlayWidth(pageWidth));

    [Theory]
    [InlineData(0, false)]
    [InlineData(560, true)]
    [InlineData(700, true)]
    [InlineData(759.5, true)]
    [InlineData(760, false)]
    [InlineData(800, false)]
    public void CompactHeight_Threshold(double windowHeight, bool compact) =>
        Assert.Equal(compact, ResponsiveLayout.IsCompactHeight(windowHeight));

    [Fact]
    public void MainWindow_Minimum_Is960x560()
    {
        var xaml = File.ReadAllText(Path.Combine(ReadOnlyGuardTests.FindDesktopSourceDir(), "MainWindow.xaml"));
        Assert.Contains("MinHeight=\"560\"", xaml);
        Assert.Contains("MinWidth=\"960\"", xaml);
        Assert.Contains("comp:ResponsiveLayout.TrackHeight=\"True\"", xaml);
    }

    // Explicit compact form: one line, no caption drawn, the caption stays in the tooltip and the spoken name
    [Fact]
    public void KpiTile_IsCompact_OneLine_CaptionAsToolTip()
    {
        Run(() =>
        {
            var tile = new KpiTile { Label = "Disabled", Value = "5", Caption = "accounts switched off", IsCompact = true, VerticalAlignment = VerticalAlignment.Top };
            RedesignR7Tests.Laid(new Border { Child = tile }, 220, 120);
            Assert.True(tile.IsCompactLayout);
            var value   = (TextBlock)tile.Template.FindName("PART_Value", tile);
            var label   = (TextBlock)tile.Template.FindName("PART_Label", tile);
            var caption = (TextBlock)tile.Template.FindName("PART_Caption", tile);
            Assert.Equal(Visibility.Collapsed, caption.Visibility);
            Assert.Equal("DISABLED", label.Text);
            Assert.Contains("accounts switched off", (string)label.ToolTip);
            Assert.Contains("accounts switched off", (string)value.ToolTip);
            Assert.Equal("Disabled: 5, accounts switched off", System.Windows.Automation.AutomationProperties.GetName(tile));
            // one line: value and label side by side, smaller than the normal 76 px tile
            var vTop = value.TransformToAncestor(tile).Transform(new Point()).Y;
            var lTop = label.TransformToAncestor(tile).Transform(new Point()).Y;
            Assert.True(Math.Abs((vTop + value.ActualHeight / 2) - (lTop + label.ActualHeight / 2)) < 2, "value and label not on one line");
            Assert.True(tile.ActualHeight < 50, $"compact tile {tile.ActualHeight:0} px high");
        });
    }

    // Automatic: a window root lower than 760 px makes every tile below it compact, and back again
    [Fact]
    public void KpiTile_FollowsWindowHeight_ThroughTrackHeight()
    {
        Run(() =>
        {
            var tile = new KpiTile { Label = "Users", Value = "48", Caption = "43 enabled" };
            var root = new Grid();
            root.Children.Add(new Border { Child = tile, VerticalAlignment = VerticalAlignment.Top });
            ResponsiveLayout.SetTrackHeight(root, true);

            RedesignR7Tests.Laid(root, 1100, 700);
            RedesignR7Tests.Laid(root, 1100, 700);   // SizeChanged → IsShort → template switch → layout
            Assert.True(tile.IsCompactLayout, "700 px high: tile not compact");
            Assert.Equal(Visibility.Collapsed, ((TextBlock)tile.Template.FindName("PART_Caption", tile)).Visibility);

            RedesignR7Tests.Laid(root, 1280, 800);
            RedesignR7Tests.Laid(root, 1280, 800);
            Assert.False(tile.IsCompactLayout, "800 px high: tile still compact");
            var caption = (TextBlock)tile.Template.FindName("PART_Caption", tile);
            Assert.Equal(Visibility.Visible, caption.Visibility);
            Assert.Equal("43 enabled", caption.Text);
        });
    }

    private static void Run(Action a) => ViewSmokeTests.OnSta(() => { ViewSmokeTests.EnsureResources(); a(); });
}

public partial class UiPreviewTests
{
    /// <summary>Shell around a page: sidebar 210 + content margins 2 × 24 (MainWindow.xaml).</summary>
    internal const double ShellChromeWidth = 258;

    // ── Polish P1: hard guard at the small sizes 1093×574 and 960×560 ──
    [Fact]
    public void Polish_KeyContent_Visible_AtSmallSizes()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-p1-layout-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                foreach (var (w, h) in PreviewOnlySizes)
                {
                    // Dashboard: score ring + value and all four severity tiles, labels not cut ("CRITI…")
                    Show(app, shell, new Scene("dashboard", m.Dashboard), w, h);
                    var dash = View(shell, "DashboardView");
                    TitleAndExport(shell, dash, $"dashboard {w}x{h}", problems);
                    foreach (var name in new[] { "ScoreRing", "ScoreValue" })
                        CheckVisible(shell, (FrameworkElement)dash.FindName(name), dash, $"dashboard {name} {w}x{h}", problems);
                    var tiles = Find<KpiTile>((FrameworkElement)dash.FindName("SeverityTiles"), _ => true).ToList();
                    if (tiles.Count != 4) problems.Add($"dashboard {w}x{h}: {tiles.Count} severity tiles, expected 4");
                    foreach (var t in tiles)
                    {
                        CheckVisible(shell, t, dash, $"dashboard tile '{t.Label}' {w}x{h}", problems);
                        var label = (TextBlock)t.Template.FindName("PART_Label", t);
                        if (IsCut(label)) problems.Add($"dashboard tile label '{label.Text}' {w}x{h}: cut ({label.ActualWidth:0} px)");
                    }

                    // Findings: list with title + export; a selected finding lies over the list with "Back"
                    Show(app, shell, new Scene("findings", m.Findings, () => m.Findings.SelectedFinding = null), w, h);
                    var findings = View(shell, "FindingsView");
                    TitleAndExport(shell, findings, $"findings {w}x{h}", problems);
                    var list = (ListBox)findings.FindName("FindingsList");
                    if (list.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement row0)
                        CheckVisible(shell, row0, list, $"findings first row {w}x{h}", problems);
                    else problems.Add($"findings first row {w}x{h}: not rendered");
                    var card = m.Findings.Findings.First(f => f.Category == "KerberoastableAccounts");
                    Show(app, shell, new Scene("findings-card", m.Findings, () => m.Findings.SelectedFinding = card), w, h);
                    findings = View(shell, "FindingsView");
                    TitleAndExport(shell, findings, $"finding card {w}x{h}", problems);
                    foreach (var name in new[] { "BackButton", "CardHeader" })
                        CheckVisible(shell, (FrameworkElement)findings.FindName(name), findings, $"finding card {name} {w}x{h}", problems);

                    // Users / Computers: list title + export, then the detail over the list
                    foreach (var (viewName, vm, open, keys) in BrowserPages(m, d))
                    {
                        Show(app, shell, new Scene(viewName, vm, CloseBrowser(m, viewName)), w, h);
                        var page = View(shell, viewName);
                        TitleAndExport(shell, page, $"{viewName} {w}x{h}", problems);
                        foreach (var k in Find<KpiTile>(page, _ => true))
                            CheckVisible(shell, k, page, $"{viewName} KPI '{k.Label}' {w}x{h}", problems);

                        Show(app, shell, new Scene(viewName, vm, open), w, h);
                        page = View(shell, viewName);
                        TitleAndExport(shell, page, $"{viewName} with detail {w}x{h}", problems);
                        CheckOverlay(shell, page, viewName, $"{w}x{h}", problems);
                        var detailView = Find<FrameworkElement>((FrameworkElement)page.FindName("DetailPanel"),
                                                                 e => e.GetType().Name.EndsWith("DetailView", StringComparison.Ordinal)).First();
                        foreach (var key in keys)
                            if (detailView.FindName(key) is FrameworkElement k)
                                CheckVisible(shell, k, page, $"{viewName} detail '{key}' {w}x{h}", problems);
                            else problems.Add($"{viewName} detail '{key}': not found");
                    }

                    // AD search: search bar stays, the detail lies over the results with "Back"
                    Show(app, shell, SearchScene(m, d), w, h);
                    var search = View(shell, "AdSearchView");
                    foreach (var name in new[] { "ModeBox", "QueryBox", "SearchButton", "DetailPanel", "BackButton" })
                        CheckVisible(shell, (FrameworkElement)search.FindName(name), search, $"search {name} {w}x{h}", problems);
                    var searchDetail = Find<FrameworkElement>(search, e => e.GetType().Name == "UserDetailView").Single();
                    CheckVisible(shell, (FrameworkElement)searchDetail.FindName("DetailHeader"), search, $"search detail header {w}x{h}", problems);
                    if (((FrameworkElement)search.FindName("ResultsPane")).Visibility != Visibility.Hidden)
                        problems.Add($"search {w}x{h}: results not hidden under the detail");
                }
            }
            catch (Exception ex) { problems.Add(ex.ToString()); }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── Polish P1: mode switch by width, "Back" keeps the selection, the row opens the detail again ──
    [Fact]
    public void Polish_ListDetail_BesideAt1280_OverAt1100_BackKeepsSelection()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-p1-mode-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;

                // denominator: one supported size per mode, otherwise one of the branches below proves nothing
                if (!ResponsiveLayout.IsOverlayWidth(1100 - ShellChromeWidth) || ResponsiveLayout.IsOverlayWidth(1280 - ShellChromeWidth))
                    problems.Add("threshold: 1100 must give the overlay, 1280 list and detail side by side");

                foreach (var (viewName, vm, open, _) in BrowserPages(m, d))
                {
                    // the shell constant used by the wave 2 guard matches the real page width
                    Show(app, shell, new Scene(viewName, vm, open), 1280, 800);
                    var page = View(shell, viewName);
                    if (Math.Abs(page.ActualWidth - (1280 - ShellChromeWidth)) > 0.5)
                        problems.Add($"{viewName}: page {page.ActualWidth:0} px at 1280, ShellChromeWidth says {1280 - ShellChromeWidth}");
                    if (ResponsiveLayout.GetIsNarrow(page)) problems.Add($"{viewName} 1280: narrow");
                    if (((FrameworkElement)page.FindName("BackButton")).Visibility == Visibility.Visible) problems.Add($"{viewName} 1280: Back shown beside the list");
                    if (((FrameworkElement)page.FindName("ListBody")).Visibility != Visibility.Visible) problems.Add($"{viewName} 1280: list body hidden");
                    if (((Grid)page.FindName("Root")).ColumnDefinitions[2].ActualWidth < 440) problems.Add($"{viewName} 1280: detail column narrower than 440");

                    Show(app, shell, new Scene(viewName, vm, open), 1100, 700);
                    page = View(shell, viewName);
                    if (!ResponsiveLayout.GetIsNarrow(page)) problems.Add($"{viewName} 1100: not narrow");
                    CheckOverlay(shell, page, viewName, "1100x700", problems);

                    // Back: detail closed, row still selected, list visible again
                    DirHealth.Desktop.ViewModels.Tables.TableViewModel table;
                    Func<bool> isOpen;
                    if (vm is UserBrowserViewModel users) { table = users.Table; isOpen = () => users.ShowDetail; }
                    else { var comps = (ComputerBrowserViewModel)vm; table = comps.Table; isOpen = () => comps.ShowDetail; }
                    var selected = table.SelectedItem;
                    if (selected is null) { problems.Add($"{viewName}: no row selected"); continue; }
                    ((Button)page.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Settle(shell, 1100, 700);
                    if (isOpen()) problems.Add($"{viewName}: Back did not close the detail");
                    if (!ReferenceEquals(selected, table.SelectedItem)) problems.Add($"{viewName}: Back changed the selection");
                    if (((FrameworkElement)page.FindName("ListBody")).Visibility != Visibility.Visible) problems.Add($"{viewName}: list body still hidden after Back");

                    // Enter / double-click on the selected row (TableViewModel.Activated) opens it again
                    table.Activate(selected);
                    if (!isOpen()) problems.Add($"{viewName}: activating the selected row did not reopen the detail");
                }

                // Findings at 1100: the card covers the list while selected, Back clears the selection
                var finding = m.Findings.Findings.First(f => f.Category == "KerberoastableAccounts");
                Show(app, shell, new Scene("findings-card", m.Findings, () => m.Findings.SelectedFinding = finding), 1100, 700);
                var fv   = View(shell, "FindingsView");
                var cardPanel = (FrameworkElement)fv.FindName("CardPanel");
                if (Grid.GetColumn(cardPanel) != 0 || Grid.GetColumnSpan(cardPanel) != 3) problems.Add("findings 1100: card not over the list");
                if (((FrameworkElement)fv.FindName("ListPane")).Visibility != Visibility.Hidden) problems.Add("findings 1100: list not hidden under the card");
                ((Button)fv.FindName("BackButton")).Command.Execute(null);
                Settle(shell, 1100, 700);
                if (m.Findings.SelectedFinding is not null) problems.Add("findings: Back kept the finding selected");
                if (cardPanel.Visibility != Visibility.Collapsed) problems.Add("findings 1100: empty card shown on a narrow page");
                if (((FrameworkElement)fv.FindName("ListPane")).Visibility != Visibility.Visible) problems.Add("findings 1100: list not back");

                // ... and beside the list at 1280
                Show(app, shell, new Scene("findings-card", m.Findings, () => m.Findings.SelectedFinding = finding), 1280, 800);
                fv = View(shell, "FindingsView");
                if (Grid.GetColumn((FrameworkElement)fv.FindName("CardPanel")) != 2) problems.Add("findings 1280: card not in its own column");
                if (((FrameworkElement)fv.FindName("BackButton")).Visibility == Visibility.Visible) problems.Add("findings 1280: Back shown beside the list");
            }
            catch (Exception ex) { problems.Add(ex.ToString()); }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── Polish P1: KPI rows compact in a low window (all pages), normal at 1280×800 ──
    [Fact]
    public void Polish_KpiRows_CompactBelow760()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-p1-kpi-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                foreach (var (w, h, compact) in new[] { (1280, 800, false), (1100, 700, true), (960, 560, true) })
                    foreach (var (viewName, vm) in new (string, BaseViewModel)[] { ("UserBrowserView", m.UserBrowser), ("DcInventoryView", m.DcInventory), ("DashboardView", m.Dashboard) })
                    {
                        Show(app, shell, new Scene(viewName, vm, viewName == "UserBrowserView" ? CloseBrowser(m, viewName) : null), w, h);
                        var tiles = Find<KpiTile>(View(shell, viewName), _ => true).ToList();
                        if (tiles.Count == 0) problems.Add($"{viewName} {w}x{h}: no KPI tiles");
                        foreach (var t in tiles)
                        {
                            if (t.IsCompactLayout != compact) problems.Add($"{viewName} '{t.Label}' {w}x{h}: compact = {t.IsCompactLayout}, expected {compact}");
                            if (compact && t.ActualHeight >= 50) problems.Add($"{viewName} '{t.Label}' {w}x{h}: compact tile {t.ActualHeight:0} px high");
                        }
                    }
            }
            catch (Exception ex) { problems.Add(ex.ToString()); }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static IEnumerable<(string View, BaseViewModel Vm, Action Open, string[] Keys)> BrowserPages(MainViewModel m, PreviewData d) =>
    [
        ("UserBrowserView", m.UserBrowser, () =>
        {
            m.UserBrowser.Table.SelectedItem = d.Featured;
            FillGroups(m.UserBrowser.Detail, d);
        }, ["UserName", "StatusChips", "ExportDossierButton"]),
        ("ComputerBrowserView", m.ComputerBrowser, () =>
        {
            m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer;
            m.ComputerBrowser.Detail.LoadLiveDetailsAsync().GetAwaiter().GetResult();
        }, ["ComputerName", "LoadLiveButton", "WmiNote"]),
    ];

    private static Action CloseBrowser(MainViewModel m, string viewName) => viewName == "UserBrowserView"
        ? () => { m.UserBrowser.Table.SelectedItem = null; m.UserBrowser.ShowDetail = false; }
        : () => { m.ComputerBrowser.Table.SelectedItem = null; m.ComputerBrowser.ShowDetail = false; };

    private static Scene SearchScene(MainViewModel m, PreviewData d) => new("search", m.AdSearch, () =>
    {
        m.AdSearch.SelectedMode = m.AdSearch.Modes[0];
        m.AdSearch.Query = "richter";
        m.AdSearch.Table.SetRows(d.SearchResults);
        m.AdSearch.HasSearched = true;
        m.AdSearch.DetailKind = SearchDetailKind.User;
        m.AdSearch.UserDetail!.LoadAsync(d.Featured).GetAwaiter().GetResult();
        FillGroups(m.AdSearch.UserDetail, d);
    });

    private static FrameworkElement View(FrameworkElement shell, string typeName) =>
        Find<FrameworkElement>(shell, e => e.GetType().Name == typeName).Single();

    // Page title and both parts of the page's export split button inside the page
    private static void TitleAndExport(FrameworkElement shell, FrameworkElement page, string what, List<string> problems)
    {
        var header = Find<PageHeader>(page, _ => true).FirstOrDefault();
        if (header is null) { problems.Add($"{what}: no page header"); return; }
        CheckVisible(shell, (FrameworkElement)header.Template.FindName("PART_Title", header), page, $"{what} title", problems);
        var export = Find<SplitButton>(header, _ => true).FirstOrDefault();
        if (export is null) { problems.Add($"{what}: no export in the page header"); return; }
        foreach (var part in new[] { "PART_Primary", "PART_DropDown" })
            CheckVisible(shell, (FrameworkElement)export.Template.FindName(part, export), page, $"{what} export {part}", problems);
    }

    // Narrow page with the detail open: detail over the list body (below the page header), list body
    // Hidden, detail column 0, no splitter, "Back" visible
    private static void CheckOverlay(FrameworkElement shell, FrameworkElement page, string viewName, string size, List<string> problems)
    {
        var detail = (FrameworkElement)page.FindName("DetailPanel");
        CheckVisible(shell, detail, page, $"{viewName} detail panel {size}", problems);
        CheckVisible(shell, (FrameworkElement)page.FindName("BackButton"), page, $"{viewName} Back {size}", problems);
        if (((FrameworkElement)page.FindName("ListBody")).Visibility != Visibility.Hidden)
            problems.Add($"{viewName} {size}: list body not hidden under the detail");
        if (((Grid)page.FindName("Root")).ColumnDefinitions[2].ActualWidth > 0.5)
            problems.Add($"{viewName} {size}: detail column not 0 on a narrow page");
        if (Find<GridSplitter>(page, _ => true).Any(s => s.Visibility == Visibility.Visible))
            problems.Add($"{viewName} {size}: splitter shown over the list");
        var header = Find<PageHeader>(page, _ => true).First();
        if (BoundsIn(detail, shell).Top < BoundsIn(header, shell).Bottom - 0.5)
            problems.Add($"{viewName} {size}: detail covers the page header");
    }

    // Text wider than its TextBlock = cut with an ellipsis
    private static bool IsCut(TextBlock t)
    {
        var text = new FormattedText(t.Text, CultureInfo.InvariantCulture, t.FlowDirection,
            new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, 1.0);
        return text.Width > t.ActualWidth + 0.5;
    }
}
