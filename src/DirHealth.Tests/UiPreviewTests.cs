using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DirHealth.Desktop;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Checks;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Services;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.Views.Login;
using Xunit;
using Xunit.Abstractions;

namespace DirHealth.Tests;

/// <summary>
/// Renders every main view of the app as PNG (1280×800 and the smallest supported size 1100×700),
/// filled with fictional data (domain contoso.local), so the UI can be reviewed without Windows.
/// CI sets UI_PREVIEW_DIR and uploads the folder as the artifact "ui-previews"; without the variable
/// the test does nothing. Same idea as <see cref="ReportPreviewTests"/> for the PDFs.
///
/// How: the real MainWindow is built with real ViewModels, its content is lifted into a Border (the
/// window is never shown — no Loaded event, so no auto-scan) and rendered with RenderTargetBitmap for
/// each CurrentView. No AD, no network, no WMI: list VMs get their rows through Table.SetRows / public
/// setters; the computer detail gets a fake <see cref="IWmiClient"/>; stores write to a temp folder.
/// Four browser VMs keep their row list in a private field that drives the "no results" overlay
/// (IsEmpty) — the test sets it by reflection instead of opening product code; a renamed field fails
/// loudly here (MissingFieldException).
///
/// What it does NOT check: whether a view looks right (that is the human review of the PNGs), real
/// window chrome (title bar of the OS, DPI scaling — renders at 96 dpi), hover/focus states of the
/// views, popups (ComboBox drop-downs, context menus) and behaviour after a real AD load. The pixel
/// check only guards against an empty/black image.
///
/// Binding errors (R1a): WPF's binding trace is collected during rendering, written to
/// binding-errors.txt next to the PNGs and ASSERTED to be empty. A deliberately wrong binding is
/// rendered first as positive control — if the trace listener were not active, that run fails
/// instead of reporting "no errors" (see also <see cref="BindingErrorTrace_CatchesAWrongBinding"/>).
/// The base-control gallery (00-gallery-*.png) is in UiGalleryPreview.cs.
/// </summary>
[Collection(WpfUiCollection.Name)]
public partial class UiPreviewTests(ITestOutputHelper output)
{
    private static readonly (int W, int H)[] Sizes = [(1280, 800), (1100, 700)];

    // Polish P1 (design re-review 2026-12-06 §4): the small sizes — 1093×574 (= 1366×768 at 125 %) and
    // the new window minimum 960×560 (replaces the former 900×600 preview). Rendered for every view;
    // the core content (title, export, detail header, WMI note, dashboard score + four tiles) has a
    // hard layout guard there: Polish_KeyContent_Visible_AtSmallSizes (PolishResponsiveTests.cs).
    private static readonly (int W, int H)[] PreviewOnlySizes = [(1093, 574), (960, 560)];

    [Fact]
    public void Render_EveryMainView_AsPng()
    {
        var dir = Environment.GetEnvironmentVariable("UI_PREVIEW_DIR");
        if (string.IsNullOrWhiteSpace(dir))
        {
            output.WriteLine("UI_PREVIEW_DIR not set — nothing rendered.");
            return;
        }
        Directory.CreateDirectory(dir);

        var failures = new List<string>();
        var written  = new List<string>();
        var bindings = new StringBuilder();
        var expected = 0;
        ViewSmokeTests.OnSta(() => expected = RenderAll(dir, failures, written, bindings));

        output.WriteLine($"written: {written.Count} of {expected} PNG(s) → {dir}");
        foreach (var w in written) output.WriteLine("  " + w);
        foreach (var f in failures) output.WriteLine("FAILED: " + f);
        Assert.True(failures.Count == 0, $"{failures.Count} view(s) failed:\n{string.Join("\n", failures)}");
        Assert.Equal(expected, written.Count);
        Assert.True(bindings.Length == 0, "binding errors while rendering:\n" + bindings);
    }

    // Positive control on its own (runs without UI_PREVIEW_DIR): the trace listener set up the way
    // RenderAll does it really receives WPF's binding errors. Without this, "no binding errors" could
    // just mean "nothing was listening".
    [Fact]
    public void BindingErrorTrace_CatchesAWrongBinding()
    {
        var caught = 0;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var log = StartBindingTrace();
            try { caught = TriggerWrongBinding(log); }
            finally { StopBindingTrace(log); }
        });
        Assert.True(caught > 0, "a binding to a missing property produced no trace message");
    }

    private static BindingErrorCollector StartBindingTrace()
    {
        var log = new BindingErrorCollector();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(log);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        return log;
    }

    private static void StopBindingTrace(BindingErrorCollector log) =>
        PresentationTraceSources.DataBindingSource.Listeners.Remove(log);

    // Renders a TextBlock bound to a property that does not exist; returns the messages caught and
    // clears them, so they never count as errors of a real scene.
    private static int TriggerWrongBinding(BindingErrorCollector log)
    {
        var probe = new TextBlock { DataContext = new object() };
        probe.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("PropertyThatDoesNotExist"));
        Layout(probe, 200, 40);
        Flush();
        var sink = new StringBuilder();
        log.Flush(sink, "positive control");
        return sink.ToString().Split('\n').Count(l => l.Contains("PropertyThatDoesNotExist"));
    }

    // ── layout guard (design review 2026-12-06, top 5) ───────────────────────
    // Runs always, not only with UI_PREVIEW_DIR: content that must never be cut off at the supported
    // sizes lies completely inside its view and inside every ScrollViewer around it.
    // What it does NOT check: text trimmed with an ellipsis inside an element that itself fits,
    // DPI scaling (96 dpi only), colours.
    [Fact]
    public void KeyContent_FullyVisible_AtSupportedSizes()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-ui-layout-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                foreach (var (w, h) in Sizes)
                {
                    // K2: all four severity tiles visible on the dashboard, not hidden in a scroll area
                    Show(app, shell, new Scene("dashboard", m.Dashboard), w, h);
                    var dash = Find<FrameworkElement>(shell, e => e.GetType().Name == "DashboardView").Single();
                    foreach (var sev in new[] { "Critical", "High", "Medium", "Low" })
                    {
                        var tile = Find<Button>(dash, b => AutomationProperties.GetName(b) == $"{sev} findings").SingleOrDefault();
                        if (tile is null) problems.Add($"{sev} tile {w}x{h}: missing");
                        else CheckVisible(shell, tile, dash, $"{sev} tile {w}x{h}", problems);
                    }
                    // R3: score ring + value, the failed-checks banner with its action, at least three
                    // "Fix first" rows and both parts of the export split button
                    foreach (var name in new[] { "ScoreRing", "ScoreValue", "FailedBanner" })
                        CheckVisible(shell, (FrameworkElement)dash.FindName(name), dash, $"dashboard {name} {w}x{h}", problems);
                    var banner = (Control)dash.FindName("FailedBanner");
                    CheckVisible(shell, (FrameworkElement)banner.Template.FindName("Action", banner), dash, $"dashboard banner action {w}x{h}", problems);
                    var fixList = (ItemsControl)dash.FindName("FixFirstList");
                    if (fixList.Items.Count < 3) problems.Add($"dashboard fix first {w}x{h}: {fixList.Items.Count} rows, expected ≥ 3");
                    for (int i = 0; i < Math.Min(3, fixList.Items.Count); i++)
                        CheckVisible(shell, (FrameworkElement)fixList.ItemContainerGenerator.ContainerFromIndex(i), dash, $"dashboard fix first row {i + 1} {w}x{h}", problems);
                    var dashExport = (DirHealth.Desktop.Components.SplitButton)dash.FindName("ExportButton");
                    foreach (var part in new[] { "PART_Primary", "PART_DropDown" })
                        CheckVisible(shell, (FrameworkElement)dashExport.Template.FindName(part, dashExport), dash, $"dashboard export {part} {w}x{h}", problems);
                    // wave 1 integration: exactly one "Run scan" in the window (the shell's, §3.2) — the
                    // dashboard header had its own primary button with the same label next to it
                    var runScans = Find<Button>(shell, b => ReferenceEquals(b.Command, m.RunScanCommand)
                                                         || ReferenceEquals(b.Command, m.Dashboard.RunScanCommand)).Count();
                    if (runScans != 1) problems.Add($"dashboard {w}x{h}: {runScans} Run scan buttons, expected 1 (title bar)");

                    // H1: every sidebar entry visible without scrolling (incl. Settings, pinned below)
                    var navStyle = (Style)Application.Current.FindResource("SidebarNavButton");
                    var nav = Find<Button>(shell, b => ReferenceEquals(b.Style, navStyle)).ToList();
                    if (nav.Count != 16) problems.Add($"sidebar {w}x{h}: {nav.Count} entries, expected 16");
                    foreach (var b in nav)
                        CheckVisible(shell, b, shell, $"sidebar entry '{AutomationProperties.GetName(b)}{b.Content as string}' {w}x{h}", problems);

                    // H2/R4: the first five short titles of the findings list lie completely inside the list
                    Show(app, shell, new Scene("findings", m.Findings, () => m.Findings.SelectedFinding = null), w, h);
                    var list = Find<ListBox>(shell, l => l.Items.Count > 0 && l.Items[0] is FindingListItem).First();
                    if (list.Items.Count < 5) problems.Add($"findings list {w}x{h}: {list.Items.Count} rows, expected ≥ 5");
                    for (var i = 0; i < Math.Min(5, list.Items.Count); i++)
                    {
                        var row   = list.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
                        var title = row is null ? null : Find<TextBlock>(row, t => t.Name == "ShortTitle").FirstOrDefault();
                        if (title is null) problems.Add($"findings short title #{i + 1} {w}x{h}: not rendered");
                        else CheckVisible(shell, title, list, $"findings short title #{i + 1} '{title.Text}' {w}x{h}", problems);
                    }

                    // R4: with a finding selected, the card header and the first affected object are visible without scrolling
                    var card = m.Findings.Findings.First(f => f.Category == "KerberoastableAccounts");
                    Show(app, shell, new Scene("findings-card", m.Findings, () => m.Findings.SelectedFinding = card), w, h);
                    var findingsView = Find<FrameworkElement>(shell, e => e.GetType().Name == "FindingsView").Single();
                    CheckVisible(shell, (FrameworkElement)findingsView.FindName("CardHeader"), findingsView, $"finding card header {w}x{h}", problems);
                    var objectsTable = (FrameworkElement)findingsView.FindName("ObjectsTable");
                    // first cell (name) of the first row — the row itself is wider than the table (horizontal scroll)
                    var firstRow     = Find<DataGridRow>(objectsTable, r => r.GetIndex() == 0).FirstOrDefault();
                    var firstObject  = firstRow is null ? null : Find<DataGridCell>(firstRow, c => c.Column?.DisplayIndex == 0).FirstOrDefault();
                    if (firstObject is null) problems.Add($"finding card first object {w}x{h}: not rendered");
                    else CheckVisible(shell, firstObject, findingsView, $"finding card first object {w}x{h}", problems);

                    // K1: the WMI note must be readable in full — cut off it read "… with … fallback."
                    Show(app, shell, new Scene("computer-detail", m.ComputerBrowser, () =>
                    {
                        m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer;
                        m.ComputerBrowser.Detail.LoadLiveDetailsAsync().GetAwaiter().GetResult();
                    }), w, h);
                    var detail = Find<FrameworkElement>(shell, e => e.GetType().Name == "ComputerDetailView").Single();
                    var note   = (FrameworkElement)detail.FindName("WmiNote");
                    CheckVisible(shell, note, detail, $"WMI note {w}x{h}", problems);
                    // R6: live-details button and every tab header of the computer detail
                    CheckVisible(shell, (FrameworkElement)detail.FindName("LoadLiveButton"), detail, $"computer detail WMI button {w}x{h}", problems);
                    foreach (var tab in Find<TabItem>(detail, _ => true))
                        CheckVisible(shell, tab, detail, $"computer detail tab '{tab.Header}' {w}x{h}", problems);

                    // R6/M13: event log — the level chip of the first row lies inside the table
                    Show(app, shell, new Scene("computer-detail-eventlog", m.ComputerBrowser, () =>
                    {
                        m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer;
                        m.ComputerBrowser.Detail.LoadLiveDetailsAsync().GetAwaiter().GetResult();
                    }, Attached: root => SelectTab(root, "ComputerDetailView", 4)), w, h);
                    var evDetail = Find<FrameworkElement>(shell, e => e.GetType().Name == "ComputerDetailView").Single();
                    var evGrid   = (FrameworkElement)evDetail.FindName("EventLogGrid");
                    var evRow    = Find<DataGridRow>(evGrid, r => r.GetIndex() == 0).FirstOrDefault();
                    var level    = evRow is null ? null : Find<DirHealth.Desktop.Components.StatusChip>(evRow, _ => true).FirstOrDefault();
                    if (level is null) problems.Add($"event log level chip {w}x{h}: not rendered");
                    else CheckVisible(shell, level, evGrid, $"event log level chip '{level.Text}' {w}x{h}", problems);

                    // R6/M11: user detail in the user browser — name, status chips and the dossier export
                    Show(app, shell, new Scene("user-detail", m.UserBrowser, () =>
                    {
                        m.UserBrowser.Table.SelectedItem = d.Featured;
                        FillGroups(m.UserBrowser.Detail, d);
                    }), w, h);
                    var userDetail = Find<FrameworkElement>(shell, e => e.GetType().Name == "UserDetailView").Single();
                    foreach (var name in new[] { "UserName", "StatusChips", "ExportDossierButton" })
                        CheckVisible(shell, (FrameworkElement)userDetail.FindName(name), shell, $"user detail {name} {w}x{h}", problems);

                    // R6/H8: AD search — search bar and the whole detail panel inside the view
                    Show(app, shell, new Scene("search", m.AdSearch, () =>
                    {
                        m.AdSearch.SelectedMode = m.AdSearch.Modes[0];
                        m.AdSearch.Query = "richter";
                        m.AdSearch.Table.SetRows(d.SearchResults);
                        m.AdSearch.HasSearched = true;
                        m.AdSearch.DetailKind = SearchDetailKind.User;
                        m.AdSearch.UserDetail!.LoadAsync(d.Featured).GetAwaiter().GetResult();
                        FillGroups(m.AdSearch.UserDetail, d);
                    }), w, h);
                    var search = Find<FrameworkElement>(shell, e => e.GetType().Name == "AdSearchView").Single();
                    foreach (var name in new[] { "ModeBox", "QueryBox", "SearchButton", "DetailPanel" })
                        CheckVisible(shell, (FrameworkElement)search.FindName(name), search, $"search {name} {w}x{h}", problems);
                    var searchDetail = Find<FrameworkElement>(search, e => e.GetType().Name == "UserDetailView").Single();
                    CheckVisible(shell, (FrameworkElement)searchDetail.FindName("DetailHeader"), search, $"search user detail header {w}x{h}", problems);

                    // R6: LDAP mode — the amber warning is visible (invariant)
                    Show(app, shell, new Scene("search-ldap", m.AdSearch, () =>
                    {
                        m.AdSearch.SelectedMode = m.AdSearch.Modes[4];
                        m.AdSearch.DetailKind = SearchDetailKind.None;
                    }), w, h);
                    var ldapView = Find<FrameworkElement>(shell, e => e.GetType().Name == "AdSearchView").Single();
                    CheckVisible(shell, (FrameworkElement)ldapView.FindName("LdapWarning"), ldapView, $"search LDAP warning {w}x{h}", problems);

                    // R1b pilot (DC inventory): page title, every KPI tile and both parts of the export
                    // split button lie completely inside the view
                    Show(app, shell, new Scene("dc-inventory", m.DcInventory), w, h);
                    var dcView = Find<FrameworkElement>(shell, e => e.GetType().Name == "DcInventoryView").Single();
                    var header = Find<DirHealth.Desktop.Components.PageHeader>(dcView, _ => true).Single();
                    CheckVisible(shell, (FrameworkElement)header.Template.FindName("PART_Title", header), dcView, $"DC page title {w}x{h}", problems);
                    var kpis = Find<DirHealth.Desktop.Components.KpiTile>(dcView, _ => true).ToList();
                    if (kpis.Count != 4) problems.Add($"DC KPI tiles {w}x{h}: {kpis.Count}, expected 4");
                    foreach (var k in kpis) CheckVisible(shell, k, dcView, $"DC KPI '{k.Label}' {w}x{h}", problems);
                    var export = Find<DirHealth.Desktop.Components.SplitButton>(dcView, _ => true).Single();
                    foreach (var part in new[] { "PART_Primary", "PART_DropDown" })
                        CheckVisible(shell, (FrameworkElement)export.Template.FindName(part, export), dcView, $"DC export {part} {w}x{h}", problems);
                }
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static IEnumerable<T> Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject =>
        Descendants(root).OfType<T>().Where(match);

    // The element is laid out, inside the container and inside every ScrollViewer viewport between them.
    private static void CheckVisible(FrameworkElement shell, FrameworkElement e, FrameworkElement container,
                                     string what, List<string> problems)
    {
        // IsVisible stays false here: the shell is never shown (no PresentationSource) — walk Visibility instead
        if (!VisibleUpTo(e, shell) || e.ActualWidth < 1 || e.ActualHeight < 1) { problems.Add($"{what}: not rendered"); return; }
        var r   = BoundsIn(e, shell);
        var box = BoundsIn(container, shell);
        box.Intersect(new Rect(0, 0, shell.ActualWidth, shell.ActualHeight));
        for (var p = VisualTreeHelper.GetParent(e); p is not null && !ReferenceEquals(p, shell); p = VisualTreeHelper.GetParent(p))
            if (p is ScrollViewer sv) box.Intersect(BoundsIn(sv, shell));
        const double tol = 0.5;
        if (box.IsEmpty || r.Left < box.Left - tol || r.Top < box.Top - tol || r.Right > box.Right + tol || r.Bottom > box.Bottom + tol)
            problems.Add($"{what}: {Fmt(r)} not inside visible area {(box.IsEmpty ? "(none)" : Fmt(box))}");
    }

    private static bool VisibleUpTo(DependencyObject e, DependencyObject root)
    {
        for (var p = e; p is not null && !ReferenceEquals(p, root); p = VisualTreeHelper.GetParent(p))
            if (p is UIElement u && u.Visibility != Visibility.Visible) return false;
        return true;
    }

    private static Rect BoundsIn(FrameworkElement e, Visual root) =>
        e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private static string Fmt(Rect r) => FormattableString.Invariant($"[{r.Left:0},{r.Top:0} – {r.Right:0},{r.Bottom:0}]");

    // ── scene runner ─────────────────────────────────────────────────────────

    // Attached runs once the view exists (e.g. to pick a tab, which is view state, not VM state)
    private sealed record Scene(string Name, BaseViewModel View, Action? Setup = null, (int W, int H)[]? Sizes = null,
                                Action<FrameworkElement>? Attached = null);

    private static int RenderAll(string dir, List<string> failures, List<string> written, StringBuilder report)
    {
        ViewSmokeTests.EnsureResources();
        var tmp = Directory.CreateTempSubdirectory("dh-ui-preview-").FullName;
        var bindingLog = StartBindingTrace();
        var expected = 0;
        try
        {
            // positive control first: no message here means the listener is deaf, not that all is well
            if (TriggerWrongBinding(bindingLog) == 0)
                failures.Add("binding trace: the deliberately wrong binding was not reported — listener inactive");

            // R1a gallery: base controls × states, tokens, long labels, the two export dialogs
            foreach (var (name, w, h, build) in GalleryScenes())
            {
                expected++;
                Try(name, failures, () =>
                {
                    var root   = build();
                    var height = h ?? AutoHeight(root, w);
                    Save(root, w, height, Path.Combine(dir, name + ".png"), written);
                });
                bindingLog.Flush(report, name);
            }

            var data = new PreviewData();
            var app  = BuildApp(data, tmp);

            // Login window: fixed 440 px wide, shown centred on a screen-sized backdrop
            foreach (var (w, h) in Sizes.Concat(PreviewOnlySizes))
            {
                expected++;
                Try($"01-login-{w}x{h}", failures, () =>
                {
                    var loginVm = new LoginViewModel(new AdConnector()) { Domain = "contoso.local", Username = @"CONTOSO\adm.jwagner", RememberCredentials = true };
                    Save(LoginScreen(loginVm).Screen, w, h, Path.Combine(dir, $"01-login-{w}x{h}.png"), written);
                });
                bindingLog.Flush(report, $"01-login-{w}x{h}");
            }
            // R7: error state of the login (input.error on the fields + message)
            expected++;
            Try("01-login-error-1100x700", failures, () =>
            {
                var loginVm = new LoginViewModel(new AdConnector()) { Domain = "contoso.local", Username = @"CONTOSO\j.wagner" };
                // the same text the login builds (wave 2: no "contoso.local\CONTOSO\…" any more)
                loginVm.ErrorMessage = $"{LoginViewModel.AccountLabel(loginVm.Domain, loginVm.Username)} is not a member of Domain Admins.";
                Save(LoginScreen(loginVm).Screen, 1100, 700, Path.Combine(dir, "01-login-error-1100x700.png"), written);
            });
            bindingLog.Flush(report, "01-login-error-1100x700");

            var shell = BuildShell(app);

            foreach (var scene in Scenes(app, data))
            {
                foreach (var (w, h) in scene.Sizes ?? Sizes.Concat(PreviewOnlySizes).ToArray())
                {
                    expected++;
                    var name = $"{scene.Name}-{w}x{h}";
                    Try(name, failures, () =>
                    {
                        Show(app, shell, scene, w, h);
                        Save(shell, w, h, Path.Combine(dir, name + ".png"), written);
                    });
                    bindingLog.Flush(report, name);
                }
            }
        }
        catch (Exception ex)
        {
            failures.Add($"setup: {ex}");
        }
        finally
        {
            StopBindingTrace(bindingLog);
            File.WriteAllText(Path.Combine(dir, "binding-errors.txt"),
                report.Length == 0 ? "No binding errors reported.\n" : report.ToString());
            try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
        }
        return expected;
    }

    private static void Try(string name, List<string> failures, Action render)
    {
        try { render(); }
        catch (Exception ex) { failures.Add($"{name}: {ex}"); }
    }

    // Main window shell: real MainWindow, content lifted out so it renders without being shown
    private static Border BuildShell(PreviewApp app)
    {
        var window    = new MainWindow(app.Main);
        var shellRoot = (UIElement)window.Content;
        window.Content = null;
        var shell = new Border { Background = Brush("BackgroundBrush"), Child = shellRoot, DataContext = app.Main };
        foreach (DictionaryEntry e in window.Resources) shell.Resources[e.Key] = e.Value;   // DataTemplates per VM
        return shell;
    }

    private static void Show(PreviewApp app, FrameworkElement shell, Scene scene, int w, int h)
    {
        // Switch away first so the view is created fresh with the prepared state —
        // several VM properties (GroupCount, counts) are read once, not notified.
        app.Main.CurrentView = ReferenceEquals(scene.View, app.Main.Dashboard) ? app.Main.Settings : app.Main.Dashboard;
        Layout(shell, w, h);
        scene.Setup?.Invoke();
        app.Main.CurrentView = scene.View;
        if (scene.Attached is { } attached)
        {
            Layout(shell, w, h);
            attached(shell);
        }
        Settle(shell, w, h);
    }

    private static IEnumerable<Scene> Scenes(PreviewApp a, PreviewData d)
    {
        var m = a.Main;
        yield return new Scene("02-dashboard", m.Dashboard);
        yield return new Scene("03-findings", m.Findings, () => m.Findings.SelectedFinding = null);
        var card = m.Findings.Findings.First(f => f.Category == "KerberoastableAccounts");
        yield return new Scene("04-findings-card", m.Findings, () => m.Findings.SelectedFinding = card);
        // the card scrolls; a tall render shows all of it (fix block, references, objects, exceptions)
        yield return new Scene("04-findings-card-full", m.Findings, () => m.Findings.SelectedFinding = card, [(1280, 2000)]);
        yield return new Scene("05-users", m.UserBrowser, () =>
        {
            m.UserBrowser.Table.SelectedItem = null;
            m.UserBrowser.ShowDetail = false;
        });
        yield return new Scene("06-user-detail", m.UserBrowser, () =>
        {
            m.UserBrowser.Table.SelectedItem = d.Featured;                 // → SelectUserAsync → detail.LoadAsync (no scanner: AD rows only)
            FillGroups(m.UserBrowser.Detail, d);
        });
        yield return new Scene("07-computers", m.ComputerBrowser, () =>
        {
            m.ComputerBrowser.Table.SelectedItem = null;
            m.ComputerBrowser.ShowDetail = false;
        });
        yield return new Scene("08-computer-detail", m.ComputerBrowser, () =>
        {
            m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer;    // → SelectComputerAsync → AD data only
            m.ComputerBrowser.Detail.LoadLiveDetailsAsync().GetAwaiter().GetResult();   // fake WMI, completes synchronously
        });
        // the live data sits on tabs behind "Overview"
        foreach (var (tab, label) in new[] { (1, "disks"), (2, "local-admins"), (4, "eventlog") })
            yield return new Scene($"08-computer-detail-{label}", m.ComputerBrowser, () =>
            {
                m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer;
                m.ComputerBrowser.Detail.LoadLiveDetailsAsync().GetAwaiter().GetResult();
            }, Attached: root => SelectTab(root, "ComputerDetailView", tab));
        yield return new Scene("09-dc-inventory", m.DcInventory);
        yield return new Scene("10-ous", m.OuBrowser, () =>
        {
            var ou = d.Ous[3];
            m.OuBrowser.Table.SelectedItem = ou;                           // → SelectOUAsync; no scanner → counts set below
            m.OuBrowser.SelectedOuUserCount = ou.UserCount;
            m.OuBrowser.SelectedOuComputerCount = ou.ComputerCount;
            m.OuBrowser.SelectedOuGroupCount = ou.GroupCount;
            m.OuBrowser.StatusMessage = "";
        });
        yield return new Scene("11-groups", m.GroupManager, () =>
        {
            m.GroupManager.Table.SelectedItem = d.Groups[0];               // → SelectGroupAsync; no scanner → detail set below
            m.GroupManager.SelectedGroup = d.GroupDetail;
            m.GroupManager.StatusMessage = "";
        });
        yield return new Scene("12-password-report", m.PasswordReport);
        yield return new Scene("13-domain-admins", m.DomainAdmins);
        yield return new Scene("14-privileged-groups", m.PrivilegedGroups);
        yield return new Scene("15-trusts", m.DomainTrust);
        yield return new Scene("16-timeline", m.Timeline);
        yield return new Scene("17-gpos", m.GpoBrowser);
        yield return new Scene("18-data-quality", m.DataQuality);
        yield return new Scene("19-search", m.AdSearch, () =>
        {
            m.AdSearch.SelectedMode = m.AdSearch.Modes[0];
            m.AdSearch.Query = "richter";
            m.AdSearch.Table.SetRows(d.SearchResults);
            m.AdSearch.HasSearched = true;
            m.AdSearch.StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(d.SearchResults.Count, "result")} found.";
            m.AdSearch.DetailKind = SearchDetailKind.User;
            m.AdSearch.UserDetail!.LoadAsync(d.Featured).GetAwaiter().GetResult();
            FillGroups(m.AdSearch.UserDetail, d);
        });
        yield return new Scene("20-search-ldap", m.AdSearch, () =>
        {
            m.AdSearch.SelectedMode = m.AdSearch.Modes[4];
            m.AdSearch.Query = "(&(objectCategory=person)(adminCount=1))";
            m.AdSearch.DetailKind = SearchDetailKind.None;
        });
        foreach (var section in new[] { "Connection", "Schedule", "Updates", "About" })
            yield return new Scene($"21-settings-{section.ToLowerInvariant()}", m.Settings, () => m.Settings.SelectedSection = section);
    }

    private static void SelectTab(FrameworkElement root, string viewTypeName, int index)
    {
        var view = Descendants(root).OfType<FrameworkElement>().FirstOrDefault(e => e.GetType().Name == viewTypeName)
                   ?? throw new InvalidOperationException($"{viewTypeName} not found in the visual tree");
        var tabs = Descendants(view).OfType<TabControl>().FirstOrDefault()
                   ?? throw new InvalidOperationException($"no TabControl in {viewTypeName}");
        if (index >= tabs.Items.Count) throw new InvalidOperationException($"{viewTypeName} has only {tabs.Items.Count} tabs");
        tabs.SelectedIndex = index;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                yield return child;
                stack.Push(child);
            }
        }
    }

    private static void FillGroups(UserDetailViewModel detail, PreviewData d)
    {
        detail.Groups.Clear();
        foreach (var g in d.FeaturedGroups) detail.Groups.Add(g);
        detail.GroupsTable.SetRows(d.FeaturedGroups);
        detail.IsTier0 = d.FeaturedGroups.Any(g => g.IsTier0);
    }

    // ── rendering ────────────────────────────────────────────────────────────

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    private static void Layout(FrameworkElement e, int w, int h)
    {
        e.Width  = w;
        e.Height = h;
        e.Measure(new Size(w, h));
        e.Arrange(new Rect(0, 0, w, h));
        e.UpdateLayout();
    }

    // Lets queued dispatcher work (deferred bindings, template/virtualisation work) run.
    private static void Flush()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void Settle(FrameworkElement root, int w, int h)
    {
        for (var round = 0; round < 3; round++)
        {
            Layout(root, w, h);
            Flush();
        }
        Layout(root, w, h);
    }

    private static void Save(FrameworkElement root, int w, int h, string path, List<string> written)
    {
        Settle(root, w, h);

        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        // opaque base first — the PNG must not be transparent where a view has no background
        var baseColor = Brush("BackgroundBrush") is SolidColorBrush sb ? Color.FromRgb(sb.Color.R, sb.Color.G, sb.Color.B) : Colors.Black;
        var fill = new DrawingVisual();
        using (var dc = fill.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(baseColor), null, new Rect(0, 0, w, h));
        bmp.Render(fill);
        bmp.Render(root);

        var distinct = DistinctColours(bmp, 64);
        if (distinct < 16) throw new InvalidOperationException($"rendered image looks empty ({distinct} distinct colours)");

        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(path)) png.Save(fs);
        written.Add(Path.GetFileName(path));
    }

    private static int DistinctColours(BitmapSource bmp, int stopAt)
    {
        var px = new int[bmp.PixelWidth * bmp.PixelHeight];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        var seen = new HashSet<int>();
        foreach (var p in px)
            if (seen.Add(p) && seen.Count >= stopAt) break;
        return seen.Count;
    }

    private sealed class BindingErrorCollector : TraceListener
    {
        private readonly StringBuilder _line = new();
        private readonly List<string> _pending = [];
        public override void Write(string? message) => _line.Append(message);
        public override void WriteLine(string? message)
        {
            _line.Append(message);
            _pending.Add(_line.ToString());
            _line.Clear();
        }
        public void Flush(StringBuilder report, string scene)
        {
            if (_pending.Count == 0) return;
            report.AppendLine($"== {scene}");
            foreach (var l in _pending.Distinct()) report.AppendLine("  " + l);
            _pending.Clear();
        }
    }

    // ── app with filled view models ──────────────────────────────────────────

    private sealed record PreviewApp(MainViewModel Main);

    private static void SetPrivate(object target, string field, object value) =>
        (target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)
         ?? throw new MissingFieldException(target.GetType().Name, field)).SetValue(target, value);

    // weekly history before this scan; the score model puts this sample domain in the high 30s
    private static readonly int[] PreviousScores = [29, 31, 30, 33, 35, 34, 38, 41];

    private static PreviewApp BuildApp(PreviewData d, string tmp)
    {
        var connector = new AdConnector { Domain = "contoso.local", Username = @"CONTOSO\adm.jwagner" };
        var scanner   = new AdScanner(connector);   // only DomainName is read; no query runs
        var nowUtc    = DateTime.UtcNow;

        // exceptions + score history in a temp folder (never %APPDATA%)
        var exceptions = new ExceptionStore(Path.Combine(tmp, "exceptions.json"));
        var kerb = d.Findings.First(f => f.Category == "KerberoastableAccounts");
        var excepted = kerb.Objects[1];
        exceptions.Add(kerb.Rule!.RuleId, ExceptionKey.For(kerb.Rule!, excepted)!, excepted.Name,
            "Legacy ERP service account; vendor migration scheduled for Q1 2027, approved by CAB-2026-114",
            nowUtc.AddDays(56), @"CONTOSO\adm.jwagner", nowUtc.AddDays(-20));

        var score = ScoreModel.Compute(FindingCatalog.All, d.Findings, d.Checks, d.Totals);
        var historyPath = Path.Combine(tmp, "history.json");
        var history = PreviousScores
            .Select((s, n) => new ScoreEntry(nowUtc.AddDays(-7 * (8 - n)), s, ScoreModel.FormulaVersion))
            .Append(new ScoreEntry(nowUtc.AddMinutes(-14), score.Score, ScoreModel.FormulaVersion)).ToList();
        File.WriteAllText(historyPath, JsonSerializer.Serialize(history));

        var dashboard = new DashboardViewModel(scanner, exceptions, new ScoreHistoryStore(historyPath));
        var findings  = new FindingsViewModel(exceptions, new AcknowledgeStore(Path.Combine(tmp, "acknowledged.json")));
        var settings  = new SettingsViewModel(connector, Path.Combine(tmp, "credentials.dat"))
        {
            ConnectionTestPassed = true, ConnectionTestResult = "✓ Connected", ConnectionInfo = "✓ contoso.local",
            AutoScanEnabled = true, AutoScanIntervalHours = 8, UpdateStatusText = "You are on the latest version.",
        };
        var wmi = new FakeWmi();

        var userDetail   = new UserDetailViewModel(null) { FindingsProvider = () => dashboard.Findings, ScanTimeProvider = () => dashboard.LastScanTime };
        var searchDetail = new UserDetailViewModel(null) { FindingsProvider = () => dashboard.Findings, ScanTimeProvider = () => dashboard.LastScanTime };
        var adSearch     = new AdSearchViewModel(new AdSearcher(connector), null, searchDetail, new ComputerDetailViewModel(wmi));

        var userBrowser = new UserBrowserViewModel(null!, userDetail);
        SetPrivate(userBrowser, "_allUsers", d.Users);
        userBrowser.Table.SetRows(d.Users);
        userBrowser.Table.StatusMessage = UserBrowserViewModel.ExpiryNotice(d.Users) ?? "";
        userBrowser.HasLoaded = true;

        var computerBrowser = new ComputerBrowserViewModel(null!, new ComputerDetailViewModel(wmi));
        SetPrivate(computerBrowser, "_allComputers", d.Computers);
        computerBrowser.Table.SetRows(d.Computers);
        computerBrowser.HasLoaded = true;

        var ouBrowser = new OuBrowserViewModel(null!);
        SetPrivate(ouBrowser, "_allOUs", d.Ous);
        ouBrowser.Table.SetRows(d.Ous);
        ouBrowser.HasLoaded = true;

        var groupManager = new GroupManagerViewModel(null!);
        SetPrivate(groupManager, "_allGroups", d.Groups);
        groupManager.Table.SetRows(d.Groups);
        groupManager.HasLoaded = true;

        var passwordReport = new PasswordReportViewModel(null!, _ => Task.FromResult(d.ExpiringUsers));
        passwordReport.LoadAsync().GetAwaiter().GetResult();

        var domainAdmins = new DomainAdminsViewModel(null!)
        {
            Group = d.DomainAdmins, StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(d.DomainAdmins.Members.Count, "member")} in {d.DomainAdmins.Name}",
        };
        var dcInventory = new DcInventoryViewModel(null!) { DomainControllers = d.Dcs, HasLoaded = true };
        dcInventory.StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(dcInventory.DcCount, "DC")} — {dcInventory.EolCount} on end-of-life OS";
        var privileged = new PrivilegedGroupsViewModel(null!) { Groups = d.Privileged };
        privileged.StatusMessage = $"{d.Privileged.Count} privileged groups · {privileged.TotalMembers} total members";
        var trusts = new DomainTrustViewModel(null!) { Trusts = d.Trusts, HasLoaded = true, StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(d.Trusts.Count, "trust")} found" };
        var timeline = new TimelineViewModel(null!) { Changes = d.Changes, HasLoaded = true, StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(d.Changes.Count, "change")} in the last 30 days" };
        var gpos = new GpoBrowserViewModel(null!) { Gpos = d.Gpos };
        gpos.StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(gpos.GpoCount, "GPO")} — {gpos.OrphanedCount} orphaned";
        var quality = new DataQualityViewModel(null!) { TotalUsers = d.Totals.Users, Attributes = d.Quality, StatusMessage = $"{DirHealth.Desktop.Core.Export.Reports.ReportText.Count(d.Totals.Users, "user account")} analysed" };

        var main = new MainViewModel(dashboard, findings, settings, adSearch, computerBrowser, userBrowser, ouBrowser,
            groupManager, passwordReport, domainAdmins, dcInventory, privileged, trusts, timeline, gpos, quality);
        // polish P2/NH2: no pinned preview version — title bar and Settings both show AppInfo.Version

        // the scan result, set the way RunScanAsync sets it (MainViewModel forwards it to Findings)
        dashboard.Checks              = d.Checks;
        dashboard.Findings            = d.Findings;
        dashboard.ScoreResult         = score;
        dashboard.ComplianceScore     = score.Score;
        dashboard.FindingsCount       = d.Findings.Count;
        dashboard.InactiveUsersCount  = d.Findings.FirstOrDefault(f => f.Category == "InactiveUsers")?.Count ?? 0;
        dashboard.PasswordIssuesCount = d.Findings.Where(f => f.Category is "PasswordNeverExpires" or "ExpiredPasswords").Sum(f => f.Count);
        dashboard.GroupIssuesCount    = d.Findings.Where(f => f.Category is "EmptyGroups" or "SingleMemberGroups").Sum(f => f.Count);
        dashboard.LastScanTime        = DateTime.Now.AddMinutes(-14).ToString("dd.MM.yyyy HH:mm:ss");
        dashboard.LastDiff = new ScanDiff
        {
            ScoreDelta       = score.Score - PreviousScores[^1],
            NewFindings      = [d.Findings[3], d.Findings[7]],
            ResolvedFindings = [new AdFinding { Title = "Built-in Guest account is enabled", Category = "GuestEnabled" }],
            ChangedFindings  = [new ScanChange(d.Findings[2], +4), new ScanChange(d.Findings[6], -3)],
        };
        dashboard.HasDiff       = true;
        dashboard.StatusMessage = $"Scan complete — {DirHealth.Desktop.Core.Export.Reports.ReportText.Count(d.Findings.Count, "finding")}";   // polish P2: failed checks only in the banner
        return new PreviewApp(main);
    }

    private sealed class FakeWmi : IWmiClient
    {
        public Task<long> PingTimeMs(string fqdn) => Task.FromResult(3L);
        public Task<List<WmiDisk>> GetDisksAsync(string fqdn) => Task.FromResult(new List<WmiDisk>
        {
            new() { Drive = "C:", TotalBytes = 255L << 30, FreeBytes = 41L << 30 },
            new() { Drive = "D:", TotalBytes = 931L << 30, FreeBytes = 612L << 30 },
        });
        public Task<List<WmiLocalAdmin>> GetLocalAdminsAsync(string fqdn) => Task.FromResult(new List<WmiLocalAdmin>
        {
            new() { Name = "Administrator", Domain = "WS-BER-014" },
            new() { Name = "Domain Admins", Domain = "CONTOSO" },
            new() { Name = "GG-Workstation-Admins", Domain = "CONTOSO" },
            new() { Name = "ben.koch", Domain = "CONTOSO" },
        });
        public Task<List<WmiLoggedOnUser>> GetLoggedOnUsersAsync(string fqdn) => Task.FromResult(new List<WmiLoggedOnUser>
        {
            new() { Name = "ben.koch", Domain = "CONTOSO" },
        });
        public Task<List<WmiEventLogEntry>> GetEventLogAsync(string fqdn, string logName, string? severityFilter, int maxEntries) =>
            Task.FromResult(Enumerable.Range(0, 30).Select(i => new WmiEventLogEntry
            {
                TimeGenerated = DateTime.Now.AddMinutes(-37 * i),
                Level   = i % 7 == 0 ? "Error" : i % 3 == 0 ? "Warning" : "Information",
                Source  = new[] { "Service Control Manager", "Microsoft-Windows-Kernel-General", "Microsoft-Windows-GroupPolicy", "Microsoft-Windows-Time-Service", "disk" }[i % 5],
                Message = i % 7 == 0 ? "The Print Spooler service terminated unexpectedly. It has done this 2 time(s)."
                        : i % 3 == 0 ? "The time provider NtpClient was unable to find a domain controller to use as a time source."
                        : "The Group Policy settings for the computer were processed successfully.",
            }).ToList());
    }

    // ── fictional data (contoso.local) ───────────────────────────────────────

    private sealed class PreviewData
    {
        private const string Sid = "S-1-5-21-1004336348-1177238915-682003330-";
        private static readonly string[] First = ["Anna", "Ben", "Clara", "David", "Eva", "Felix", "Greta", "Henrik", "Ida", "Jonas",
                                                  "Karla", "Lukas", "Mia", "Noah", "Olga", "Paul", "Rosa", "Simon", "Tara", "Uwe"];
        private static readonly string[] Last  = ["Schmidt", "Meyer", "Wagner", "Becker", "Hoffmann", "Koch", "Richter", "Klein",
                                                  "Wolf", "Neumann", "Schwarz", "Braun", "Lange", "Fischer", "Weber"];
        private static readonly string[] Departments = ["IT Operations", "Finance", "Sales", "Human Resources", "Logistics", "Marketing", "Engineering", "Facility Management"];
        private static readonly string[] Titles      = ["Systems Engineer", "Accountant", "Account Manager", "HR Specialist", "Dispatcher", "Content Manager", "Developer", "Technician"];
        private static readonly string[] Cities      = ["Berlin", "Hamburg", "Munich"];

        public readonly DateTime NowUtc = DateTime.UtcNow;
        public List<AdUser> Users { get; }
        public AdUser Featured => Users[3];
        public List<AdUserGroup> FeaturedGroups { get; }
        public List<AdUser> ExpiringUsers { get; }
        public List<AdComputer> Computers { get; }
        public AdComputer FeaturedComputer => Computers.First(c => c.Name == "WS-BER-014");
        public List<AdFinding> Findings { get; }
        public List<CheckResult> Checks { get; }
        public ScanTotals Totals { get; } = new(1842, 312, 655);
        public List<AdOU> Ous { get; }
        public List<AdGroup> Groups { get; }
        public AdGroupDetail GroupDetail { get; }
        public AdGroupDetail DomainAdmins { get; }
        public List<AdDomainController> Dcs { get; }
        public List<AdDomainTrust> Trusts { get; }
        public List<AdRecentChange> Changes { get; }
        public List<AdGpo> Gpos { get; }
        public List<AdAttributeCompleteness> Quality { get; }
        public List<PrivilegedGroupSummary> Privileged { get; }
        public List<AdSearchResult> SearchResults { get; }

        public PreviewData()
        {
            Users = Enumerable.Range(0, 48).Select(MakeUser).ToList();
            var f = Featured;
            f.Department = "IT Operations"; f.Title = "Senior Systems Engineer"; f.IsEnabled = true; f.AdminCount = true;
            f.HasSpn = true; f.Spns = ["MSSQLSvc/sql01.contoso.local:1433"]; f.LastLogon = NowUtc.AddHours(-30);
            f.Description = "Tier 0 admin — on-call rotation";

            FeaturedGroups = MakeFeaturedGroups(f);
            ExpiringUsers  = Enumerable.Range(0, 26).Select(i =>
            {
                var u = MakeUser(i + 60);
                var days = -4 + i;
                u.IsEnabled = true; u.PasswordNeverExpires = false; u.PasswordExpiryState = CheckLogic.PasswordExpiryState.Expires;
                u.DaysUntilPasswordExpiry = days; u.PasswordExpires = NowUtc.Date.AddDays(days);
                return u;
            }).ToList();
            Computers  = MakeComputers();
            Findings   = MakeFindings();
            Checks     = MakeChecks(Findings);
            Ous        = MakeOus();
            Groups     = MakeGroups();
            GroupDetail = new AdGroupDetail
            {
                Name = Groups[0].Name, Description = Groups[0].Description, GroupScope = Groups[0].GroupScope,
                DistinguishedName = Groups[0].DistinguishedName,
                Members = Users.Take(14).Select(Member).ToList(),
            };
            DomainAdmins = new AdGroupDetail
            {
                Name = "Domain Admins", Description = "Designated administrators of the domain", GroupScope = "Global",
                DistinguishedName = "CN=Domain Admins,CN=Users,DC=contoso,DC=local",
                Members = [new AdGroupMember { Name = "Administrator", SamAccountName = "Administrator", ObjectType = "User", DistinguishedName = "CN=Administrator,CN=Users,DC=contoso,DC=local" },
                           Member(Featured), Member(Users[11]), Member(Users[19]),
                           new AdGroupMember { Name = "svc.backup", SamAccountName = "svc.backup", ObjectType = "User", DistinguishedName = "CN=svc.backup,OU=Service Accounts,DC=contoso,DC=local" },
                           new AdGroupMember { Name = "GG-Tier0-Admins", SamAccountName = "GG-Tier0-Admins", ObjectType = "Group", DistinguishedName = "CN=GG-Tier0-Admins,OU=Groups,OU=Admin,DC=contoso,DC=local" }],
            };
            Dcs        = MakeDcs();
            Trusts     =
            [
                new() { Name = "fabrikam.local", TrustType = "External", Direction = "Bidirectional" },
                new() { Name = "corp.fabrikam.local", TrustType = "Forest", Direction = "Outbound", IsForestTrust = true },
                new() { Name = "eu.contoso.local", TrustType = "Parent-Child", Direction = "Bidirectional" },
                new() { Name = "legacy-nt4", TrustType = "Downlevel", Direction = "Inbound" },
            ];
            Changes    = Enumerable.Range(0, 42).Select(i => new AdRecentChange
            {
                Name = i % 3 == 0 ? Computers[i % Computers.Count].Name : Users[i % Users.Count].SamAccountName,
                ObjectType = i % 3 == 0 ? "Computer" : "User",
                Action = i % 4 == 0 ? "Created" : "Modified",
                ChangedAt = NowUtc.AddHours(-17 * i - 2),
                DistinguishedName = i % 3 == 0 ? Computers[i % Computers.Count].DistinguishedName : Users[i % Users.Count].DistinguishedName,
            }).ToList();
            Gpos       = MakeGpos();
            Quality    =
            [
                Q("Email", "mail", 1798), Q("Department", "department", 1520), Q("Job title", "title", 1411),
                Q("Manager", "manager", 1087), Q("Phone", "telephoneNumber", 934), Q("Office", "physicalDeliveryOfficeName", 1265),
                Q("Company", "company", 1842), Q("Employee ID", "employeeID", 612), Q("Mobile", "mobile", 401), Q("Description", "description", 228),
            ];
            Privileged = MakePrivileged();
            SearchResults = Users.Where((_, i) => i % 2 == 0).Take(14).Select(u => new AdSearchResult
            {
                ObjectType = AdObjectType.User, Name = u.SamAccountName, DisplayName = u.DisplayName, SamAccountName = u.SamAccountName,
                Email = u.Email, Sid = u.Sid, DistinguishedName = u.DistinguishedName, OU = u.Ou, IsEnabled = u.IsEnabled,
            }).Prepend(new AdSearchResult
            {
                ObjectType = AdObjectType.User, Name = Featured.SamAccountName, DisplayName = Featured.DisplayName, SamAccountName = Featured.SamAccountName,
                Email = Featured.Email, Sid = Featured.Sid, DistinguishedName = Featured.DistinguishedName, OU = Featured.Ou, IsEnabled = true,
            }).Concat(Computers.Take(5).Select(c => new AdSearchResult
            {
                ObjectType = AdObjectType.Computer, Name = c.Name, DisplayName = c.Name, SamAccountName = c.Name + "$",
                Sid = c.Sid, DistinguishedName = c.DistinguishedName, OU = c.Ou, IsEnabled = c.IsEnabled,
            })).Concat(Groups.Take(4).Select(g => new AdSearchResult
            {
                ObjectType = AdObjectType.Group, Name = g.Name, DisplayName = g.Name, SamAccountName = g.Name,
                Sid = g.Sid, DistinguishedName = g.DistinguishedName, OU = "OU=Groups,DC=contoso,DC=local", IsEnabled = true,
            })).Append(new AdSearchResult
            {
                ObjectType = AdObjectType.OrganizationalUnit, Name = "Wagner Logistics", DisplayName = "Wagner Logistics",
                DistinguishedName = "OU=Wagner Logistics,OU=Partners,DC=contoso,DC=local", OU = "OU=Partners,DC=contoso,DC=local", IsEnabled = true,
            }).ToList();
        }

        private static AdAttributeCompleteness Q(string label, string ldap, int filled) =>
            new() { AttributeName = label, LdapName = ldap, FilledCount = filled, TotalCount = 1842 };

        private AdUser MakeUser(int i)
        {
            string first = First[i % First.Length], last = Last[(i * 7) % Last.Length];
            var sam      = $"{first}.{last}".ToLowerInvariant();
            var city     = Cities[i % Cities.Length];
            var enabled  = i % 9 != 4;
            var never    = i % 6 == 0;
            var pwdAge   = (i * 17) % 400;
            var state    = never ? CheckLogic.PasswordExpiryState.NoExpiry
                         : i % 23 == 7 ? CheckLogic.PasswordExpiryState.Unreadable
                         : CheckLogic.PasswordExpiryState.Expires;
            int? daysLeft = state == CheckLogic.PasswordExpiryState.Expires ? 180 - pwdAge : null;
            return new AdUser
            {
                SamAccountName = sam, DisplayName = $"{first} {last}", Email = $"{sam}@contoso.local",
                DistinguishedName = $"CN={first} {last},OU=Users,OU={city},DC=contoso,DC=local",
                IsEnabled = enabled, PasswordNeverExpires = never, PasswordExpiryState = state,
                LastLogon = i % 11 == 5 ? null : NowUtc.AddDays(-((i * 13) % 200)).AddHours(-i),
                PasswordLastSet = NowUtc.AddDays(-pwdAge),
                DaysUntilPasswordExpiry = daysLeft,
                PasswordExpires = daysLeft is { } dl ? NowUtc.Date.AddDays(dl) : null,
                Sid = Sid + (1100 + i), UserAccountControl = 512 | (enabled ? 0 : 2) | (never ? 0x10000 : 0),
                WhenCreated = NowUtc.AddDays(-200 - i * 37), Department = Departments[i % Departments.Length],
                Title = Titles[i % Titles.Length], AdminCount = i % 8 == 3,
                HasSpn = i % 10 == 2, Spns = i % 10 == 2 ? [$"HTTP/app{i:D2}.contoso.local"] : [],
                Manager = $"CN={First[(i + 3) % First.Length]} {Last[(i + 5) % Last.Length]},OU=Users,OU={city},DC=contoso,DC=local",
            };
        }

        private static AdGroupMember Member(AdUser u) =>
            new() { Name = u.DisplayName, SamAccountName = u.SamAccountName, ObjectType = "User", DistinguishedName = u.DistinguishedName };

        private static List<AdUserGroup> MakeFeaturedGroups(AdUser u)
        {
            var sam = u.SamAccountName;
            var list = new List<AdUserGroup>
            {
                new() { Name = "Domain Admins", Kind = GroupMembershipKind.Nested, Sid = Sid + "512",
                        DistinguishedName = "CN=Domain Admins,CN=Users,DC=contoso,DC=local", Path = $"{sam} → GG-Tier0-Admins → Domain Admins" },
                new() { Name = "GG-Tier0-Admins", Kind = GroupMembershipKind.Direct, Sid = Sid + "3001",
                        DistinguishedName = "CN=GG-Tier0-Admins,OU=Groups,OU=Admin,DC=contoso,DC=local", Path = $"{sam} → GG-Tier0-Admins" },
                new() { Name = "Domain Users", Kind = GroupMembershipKind.Primary, Sid = Sid + "513",
                        DistinguishedName = "CN=Domain Users,CN=Users,DC=contoso,DC=local", Path = $"{sam} → Domain Users" },
            };
            list.AddRange(Enumerable.Range(0, 12).Select(i =>
            {
                var name = $"APP-{(i % 2 == 0 ? "SharePoint" : "FileShare")}-{i:D2}-ReadWrite";
                return new AdUserGroup
                {
                    Name = name, Kind = i % 3 == 0 ? GroupMembershipKind.Nested : GroupMembershipKind.Direct,
                    Sid = Sid + (3100 + i), DistinguishedName = $"CN={name},OU=Groups,DC=contoso,DC=local",
                    Path = i % 3 == 0 ? $"{sam} → GG-IT-Staff → {name}" : $"{sam} → {name}",
                };
            }));
            return list;
        }

        private List<AdComputer> MakeComputers()
        {
            var list = new List<AdComputer>();
            void Add(string name, string os, string ver, string ou, bool dc = false, bool enabled = true, int lastDays = 1, DateTime? eol = null) =>
                list.Add(new AdComputer
                {
                    Name = name, OperatingSystem = os, OsVersion = ver, IsDomainController = dc, IsEnabled = enabled,
                    LastLogon = NowUtc.AddDays(-lastDays).AddHours(-list.Count), IsEol = eol is not null, EolDate = eol,
                    DistinguishedName = $"CN={name},{ou},DC=contoso,DC=local", Sid = Sid + (5000 + list.Count),
                    DnsHostName = $"{name.ToLowerInvariant()}.contoso.local",
                });
            Add("DC01", "Windows Server 2022 Standard", "10.0 (20348)", "OU=Domain Controllers", dc: true);
            Add("DC02", "Windows Server 2022 Standard", "10.0 (20348)", "OU=Domain Controllers", dc: true);
            Add("DC03", "Windows Server 2012 R2 Standard", "6.3 (9600)", "OU=Domain Controllers", dc: true, eol: new DateTime(2023, 10, 10));
            Add("SRV-FS01", "Windows Server 2019 Standard", "10.0 (17763)", "OU=Servers");
            Add("SRV-SQL01", "Windows Server 2019 Datacenter", "10.0 (17763)", "OU=Servers");
            Add("SRV-APP01", "Windows Server 2016 Standard", "10.0 (14393)", "OU=Servers");
            Add("SRV-APP02", "Windows Server 2012 R2 Standard", "6.3 (9600)", "OU=Servers", eol: new DateTime(2023, 10, 10));
            Add("SRV-PRINT01", "Windows Server 2008 R2 Enterprise", "6.1 (7601)", "OU=Servers", lastDays: 140, eol: new DateTime(2020, 1, 14));
            for (var i = 0; i < 30; i++)
            {
                var city = Cities[i % 3];
                var w11  = i % 3 != 2;
                Add($"WS-{city[..3].ToUpperInvariant()}-{i + 1:D3}", w11 ? "Windows 11 Enterprise" : "Windows 10 Enterprise",
                    w11 ? "10.0 (22631)" : "10.0 (19045)", $"OU=Workstations,OU={city}",
                    enabled: i % 13 != 6, lastDays: i % 7 == 3 ? 95 + i : i % 5);
            }
            Add("WS-BER-014", "Windows 11 Enterprise", "10.0 (22631)", "OU=Workstations,OU=Berlin");
            Add("LT-HAM-007", "Windows 7 Professional", "6.1 (7601)", "OU=Laptops,OU=Hamburg", lastDays: 410, eol: new DateTime(2020, 1, 14));
            return list;
        }

        private List<AdFinding> MakeFindings()
        {
            var plan = new (string Category, FindingSeverity Severity, int Objects)[]
            {
                ("PasswordNotRequired",   FindingSeverity.Critical, 1),
                ("KerberoastableAccounts", FindingSeverity.High,    3),
                ("AsRepRoasting",         FindingSeverity.High,     1),
                ("ComputersWithoutLaps",  FindingSeverity.High,    28),
                ("KrbtgtPasswordOld",     FindingSeverity.Medium,   1),
                ("PasswordNeverExpires",  FindingSeverity.Medium,  31),
                ("StaleDomainAdmins",     FindingSeverity.Medium,   1),
                ("EolOperatingSystems",   FindingSeverity.Medium,   5),
                ("InactiveUsers",         FindingSeverity.Low,     34),
                ("InactiveComputers",     FindingSeverity.Low,     12),
                ("EmptyGroups",           FindingSeverity.Low,     18),
                ("SingleMemberGroups",    FindingSeverity.Low,     12),
                ("AdminSdHolderAccounts", FindingSeverity.Low,      5),
            };
            var list = new List<AdFinding>();
            for (var k = 0; k < plan.Length; k++)
            {
                if (FindingCatalog.Get(plan[k].Category) is not { } r) continue;
                var n = plan[k].Objects;
                List<AffectedObject> objs;
                if (r.Category is "EolOperatingSystems")
                    objs = Computers.Where(c => c.IsEol).Select(c => AffectedObject.FromComputer(c, $"{c.OperatingSystem} (end of support {c.EolDate:yyyy-MM-dd})")).ToList();
                else if (r.Category.Contains("Computer"))
                    objs = Enumerable.Range(0, n).Select(i => AffectedObject.FromComputer(Computers[(i + 3) % Computers.Count],
                        i % 4 == 0 ? $"last logon {Computers[(i + 3) % Computers.Count].LastLogon:yyyy-MM-dd}" : "")).ToList();
                else if (r.Category is "EmptyGroups" or "SingleMemberGroups")
                    objs = Enumerable.Range(0, n).Select(i => new AffectedObject
                    {
                        Name = $"GG-{(r.Category == "EmptyGroups" ? "Project" : "Share")}-{i + 1:D2}", Type = AffectedObjectType.Group,
                        DistinguishedName = $"CN=GG-Project-{i + 1:D2},OU=Groups,DC=contoso,DC=local", Sid = Sid + (4000 + k * 50 + i),
                    }).ToList();
                else if (r.Category is "KrbtgtPasswordOld")
                    objs = [new AffectedObject { Name = "krbtgt", Type = AffectedObjectType.User, Detail = "password last set 2019-04-02 (2,440 days)",
                                                  DistinguishedName = "CN=krbtgt,CN=Users,DC=contoso,DC=local", Sid = Sid + "502" }];
                else
                {
                    objs = Enumerable.Range(0, n).Select(i =>
                    {
                        var u = Users[(k * 5 + i + 4) % Users.Count];
                        var o = AffectedObject.FromUser(u);
                        o.Detail = i % 4 == 1 ? $"last logon {u.LastLogon:yyyy-MM-dd}" : "";
                        return o;
                    }).ToList();
                    // the featured user appears in these findings ("Affected by Findings" in the user detail)
                    if (r.Category is "KerberoastableAccounts" or "PasswordNeverExpires")
                        objs[0] = AffectedObject.FromUser(Featured);
                }
                list.Add(new AdFinding
                {
                    Category = r.Category, Severity = plan[k].Severity, Count = objs.Count, Objects = objs,
                    Title = r.What.Length > 0 ? r.What : r.Category, Description = r.Why,
                });
            }
            return list;
        }

        private static List<CheckResult> MakeChecks(List<AdFinding> findings)
        {
            var checks = FindingCatalog.All.Select(r =>
            {
                var f = findings.FirstOrDefault(x => x.Category == r.Category);
                return f is not null ? new CheckResult(r.Category, r.RuleId, CheckStatus.Found, "", f.Count)
                                     : new CheckResult(r.Category, r.RuleId, CheckStatus.Passed, "", 0);
            }).ToList();
            var failed = checks.FindIndex(c => c.Status == CheckStatus.Passed);
            checks[failed] = checks[failed] with { Status = CheckStatus.Failed, Reason = "LDAP query timed out after 120 s (DC01.contoso.local)" };
            var na = checks.FindLastIndex(c => c.Status == CheckStatus.Passed);
            checks[na] = checks[na] with { Status = CheckStatus.NotApplicable, Reason = "No forest trusts configured" };
            return checks;
        }

        private static List<AdOU> MakeOus()
        {
            var list = new List<AdOU>();
            foreach (var city in Cities)
            {
                list.Add(new AdOU { Name = city, DistinguishedName = $"OU={city},DC=contoso,DC=local", Description = $"Site {city}" });
                foreach (var (sub, desc, u, c, g) in new[]
                {
                    ("Users", "Staff accounts", 410, 0, 6), ("Workstations", "Managed desktops", 0, 160, 2),
                    ("Laptops", "Mobile devices", 0, 48, 1), ("Groups", "Resource and role groups", 0, 0, 74),
                    ("Service Accounts", "Application service accounts — owner in description", 23, 0, 0),
                })
                    list.Add(new AdOU { Name = sub, DistinguishedName = $"OU={sub},OU={city},DC=contoso,DC=local", Description = desc,
                                        UserCount = u + city.Length, ComputerCount = c, GroupCount = g });
            }
            list.Add(new AdOU { Name = "Domain Controllers", DistinguishedName = "OU=Domain Controllers,DC=contoso,DC=local", Description = "Default container for new domain controllers", ComputerCount = 3 });
            list.Add(new AdOU { Name = "Servers", DistinguishedName = "OU=Servers,DC=contoso,DC=local", Description = "Member servers", ComputerCount = 41 });
            list.Add(new AdOU { Name = "Admin", DistinguishedName = "OU=Admin,DC=contoso,DC=local", Description = "Tier 0 / Tier 1 admin accounts", UserCount = 14, GroupCount = 9 });
            list.Add(new AdOU { Name = "Partners", DistinguishedName = "OU=Partners,DC=contoso,DC=local", Description = "", UserCount = 37 });
            list.Add(new AdOU { Name = "Disabled Objects", DistinguishedName = "OU=Disabled Objects,DC=contoso,DC=local", Description = "Parked before deletion (90 days)", UserCount = 112, ComputerCount = 29 });
            return list;
        }

        private static List<AdGroup> MakeGroups()
        {
            string[] names = ["GG-IT-Admins", "GG-Tier0-Admins", "GG-Workstation-Admins", "GG-Helpdesk", "GG-Finance", "GG-Sales", "GG-HR",
                              "GG-Logistics", "GG-Marketing", "GG-Engineering", "GG-VPN-Users", "GG-WiFi-Corporate", "GG-Printers-Berlin",
                              "GG-Printers-Hamburg", "GG-Printers-Munich", "DL-FileShare-Finance-RW", "DL-FileShare-Finance-RO",
                              "DL-FileShare-Sales-RW", "DL-SharePoint-Intranet-Edit", "DL-SQL01-Reporting", "UG-All-Staff",
                              "UG-Management", "GG-Project-Atlas", "GG-Project-Nimbus", "GG-Contractors", "GG-Service-Accounts",
                              "GG-Backup-Operators-Ext", "DL-RDS-Users", "GG-MFA-Exempt", "GG-Legacy-App-Users", "GG-Audit-Readers",
                              "GG-Security-Team"];
            return names.Select((n, i) => new AdGroup
            {
                Name = n, MemberCount = n == "GG-Project-Nimbus" ? 0 : (i * 37) % 260 + 1,
                Description = n.StartsWith("DL-", StringComparison.Ordinal) ? "Domain local — resource permission" : n.StartsWith("UG-", StringComparison.Ordinal) ? "Universal distribution" : "Global role group",
                GroupScope = n.StartsWith("DL-", StringComparison.Ordinal) ? "DomainLocal" : n.StartsWith("UG-", StringComparison.Ordinal) ? "Universal" : "Global",
                DistinguishedName = $"CN={n},OU=Groups,OU={Cities[i % 3]},DC=contoso,DC=local", Sid = Sid + (3000 + i),
            }).ToList();
        }

        private List<AdDomainController> MakeDcs() =>
        [
            new() { Name = "DC01", OperatingSystem = "Windows Server 2022 Standard", OsVersion = "10.0 (20348)", IsGlobalCatalog = true,
                    FsmoRoles = ["PDC Emulator", "RID Master", "Infrastructure Master"], LastLogon = NowUtc.AddHours(-3),
                    DistinguishedName = "CN=DC01,OU=Domain Controllers,DC=contoso,DC=local" },
            new() { Name = "DC02", OperatingSystem = "Windows Server 2022 Standard", OsVersion = "10.0 (20348)", IsGlobalCatalog = true,
                    FsmoRoles = ["Schema Master", "Domain Naming Master"], LastLogon = NowUtc.AddHours(-5),
                    DistinguishedName = "CN=DC02,OU=Domain Controllers,DC=contoso,DC=local" },
            new() { Name = "DC03", OperatingSystem = "Windows Server 2012 R2 Standard", OsVersion = "6.3 (9600)", IsGlobalCatalog = false,
                    LastLogon = NowUtc.AddDays(-2), IsEol = true, EolDate = new DateTime(2023, 10, 10),
                    DistinguishedName = "CN=DC03,OU=Domain Controllers,DC=contoso,DC=local" },
        ];

        private List<AdGpo> MakeGpos()
        {
            string[] names = ["Default Domain Policy", "Default Domain Controllers Policy", "SEC - Baseline Workstations", "SEC - Baseline Servers",
                              "SEC - LAPS", "SEC - Disable SMBv1", "SEC - Credential Guard", "SEC - Firewall Domain Profile",
                              "USR - Drive Mappings Berlin", "USR - Drive Mappings Hamburg", "USR - Drive Mappings Munich", "USR - Printer Deployment",
                              "USR - Desktop Wallpaper", "USR - Office Settings", "CMP - Windows Update Ring 1", "CMP - Windows Update Ring 2",
                              "CMP - BitLocker", "CMP - Power Settings", "CMP - Edge Settings", "CMP - Remote Desktop",
                              "TEST - Old Proxy Settings", "TEST - Kiosk Mode", "Copy of SEC - Baseline Workstations", "OLD - Windows 7 Settings",
                              "SEC - Audit Policy", "SEC - Restricted Groups", "CMP - Time Sync", "USR - Folder Redirection"];
            return names.Select((n, i) => new AdGpo
            {
                DisplayName = n, Guid = $"{{{new Guid(i + 1, (short)(i * 3), 0x4a1b, 0x9c, 0x2d, 0x11, 0x22, 0x33, 0x44, 0x55, (byte)i).ToString().ToUpperInvariant()}}}",
                WhenCreated = NowUtc.AddDays(-2400 + i * 71), WhenChanged = NowUtc.AddDays(-(i * 23) % 700),
                LinkCount = n.StartsWith("TEST", StringComparison.Ordinal) || n.StartsWith("Copy", StringComparison.Ordinal) || n.StartsWith("OLD", StringComparison.Ordinal) ? 0 : 1 + i % 4,
                Status = n.StartsWith("TEST", StringComparison.Ordinal) || n.StartsWith("Copy", StringComparison.Ordinal) ? "Orphaned"
                       : n.StartsWith("OLD", StringComparison.Ordinal) ? "Disabled" : "Active",
            }).ToList();
        }

        private List<PrivilegedGroupSummary> MakePrivileged()
        {
            PrivilegedGroupSummary G(string name, string risk, params string[] members) =>
                new() { Name = name, RiskDescription = risk, Members = [.. members], MemberCount = members.Length };
            return
            [
                G("Domain Admins", "Full control of the domain", "Administrator", Featured.SamAccountName, Users[11].SamAccountName, Users[19].SamAccountName, "svc.backup", "GG-Tier0-Admins"),
                G("Enterprise Admins", "Full control of the forest", "Administrator"),
                G("Schema Admins", "Can change the AD schema", "Administrator", Users[11].SamAccountName),
                G("Administrators", "Built-in admins of every DC", "Administrator", "Domain Admins", "Enterprise Admins", "svc.sccm"),
                G("Account Operators", "Can create and modify most accounts", Users[7].SamAccountName, Users[23].SamAccountName),
                G("Backup Operators", "Can back up and restore DCs (read NTDS.dit)", "svc.backup", Users[30].SamAccountName),
                G("Server Operators", "Can log on to DCs and change services"),
                G("Print Operators", "Can load drivers on DCs"),
                G("DnsAdmins", "Can load a DLL into the DNS service on DCs", Users[15].SamAccountName),
                G("Group Policy Creator Owners", "Can create GPOs", Users[2].SamAccountName, Users[9].SamAccountName, Users[27].SamAccountName),
                G("Key Admins", "Can write msDS-KeyCredentialLink"),
                new() { Name = "Enterprise Key Admins", RiskDescription = "Can write msDS-KeyCredentialLink forest-wide", NotFoundReason = "not present in this forest (functional level 2012 R2)" },
            ];
        }
    }
}

/// <summary>Tests that build WPF views on their own STA thread with the shared Application resources
/// (<see cref="ViewSmokeTests"/>, <see cref="UiPreviewTests"/>): run one at a time.</summary>
[CollectionDefinition(Name)]
public sealed class WpfUiCollection
{
    public const string Name = "WPF UI";
}
