using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// R2 — shell and navigation (design review 2026-12-06 §3.2; H1, N2, N3, N8): sidebar grouping,
/// icon set, branding once, title-bar context (domain + data freshness), global search (Ctrl+K),
/// global Run scan, status bar. Layout checks of the rendered shell are in the
/// <see cref="UiPreviewTests"/> part at the end of this file (they reuse its shell builder).
/// What it does NOT check: real keyboard focus after Ctrl+K (needs a shown window — only the
/// binding is checked), the look of the icons (human review of the preview PNGs), DPI scaling.
/// </summary>
[Collection(WpfUiCollection.Name)]
public class RedesignR2Tests
{
    // ── title bar / status bar texts ─────────────────────────────────────────

    [Theory]
    [InlineData("06.12.2026 14:03:11", "Data from 2026-12-06 14:03")]
    [InlineData("31.01.2027 09:05:59", "Data from 2027-01-31 09:05")]
    [InlineData("Never", "No scan yet")]
    [InlineData("", "No scan yet")]
    [InlineData(null, "No scan yet")]
    [InlineData("yesterday-ish", "Data from yesterday-ish")]   // unknown format: shown as stored, not hidden
    public void DataFrom_IsoDate_OrNoScanYet(string? stored, string expected) =>
        Assert.Equal(expected, MainViewModel.DataFrom(stored));

    [Fact]
    public void ShellStatus_CachedResults_DoNotRepeatTheScanTime()
    {
        // wave 1 integration: the dashboard flags its cache notice explicitly (no text-prefix check)
        var s = MainViewModel.ShellStatusFor("Last scan: 06.12.2026 14:03:11 — 13 findings", isCachedNotice: true, 13);
        Assert.DoesNotContain("06.12.2026", s);
        Assert.Contains("cached", s);
        Assert.Contains("13 findings.", s);
        Assert.DoesNotContain("(s)", s);
        // backlog 2026-12-07: a real plural, also for one finding
        Assert.Contains("— 1 finding.", MainViewModel.ShellStatusFor("x", isCachedNotice: true, 1));
    }

    [Theory]
    [InlineData("Scanning Active Directory…")]
    [InlineData("Scan complete — 13 findings, 1 check failed")]
    [InlineData("Scan failed: The server is not operational.")]
    public void ShellStatus_OtherMessages_PassThrough(string message) =>
        Assert.Equal(message, MainViewModel.ShellStatusFor(message, isCachedNotice: false, 13));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void ShellStatus_Empty_IsReady(string? message) =>
        Assert.Equal("Ready", MainViewModel.ShellStatusFor(message, isCachedNotice: false, 0));

    // ── global Run scan / global search (real ViewModels, no AD) ─────────────

    [Fact]
    public void RunScan_DisabledWhileTheDashboardScans_AndSaysSo()
    {
        ViewSmokeTests.OnSta(() =>
        {
            var tmp = Directory.CreateTempSubdirectory("dh-r2-").FullName;
            try
            {
                var main = UiPreviewTests.BuildBareMain(tmp);
                var raised = new List<string?>();
                main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

                Assert.True(main.RunScanCommand.CanExecute(null));
                Assert.Equal("Run scan", main.RunScanLabel);

                main.Dashboard.IsBusy = true;      // what Dashboard.RunScanAsync sets while it runs
                Assert.False(main.RunScanCommand.CanExecute(null));
                Assert.True(main.IsScanning);
                Assert.Equal("Scanning…", main.RunScanLabel);
                Assert.Contains(nameof(MainViewModel.IsScanning), raised);
                Assert.Contains(nameof(MainViewModel.RunScanLabel), raised);

                main.Dashboard.IsBusy = false;
                Assert.True(main.RunScanCommand.CanExecute(null));
            }
            finally { TryDelete(tmp); }
        });
    }

    [Fact]
    public void DataFromText_FollowsTheDashboardScanTime()
    {
        ViewSmokeTests.OnSta(() =>
        {
            var tmp = Directory.CreateTempSubdirectory("dh-r2-").FullName;
            try
            {
                var main = UiPreviewTests.BuildBareMain(tmp);
                var raised = new List<string?>();
                main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

                main.Dashboard.LastScanTime = "06.12.2026 14:03:11";
                Assert.Contains(nameof(MainViewModel.DataFromText), raised);
                Assert.Equal("Data from 2026-12-06 14:03", main.DataFromText);

                main.Dashboard.StatusMessage = "Scan complete — 2 finding(s)";
                Assert.Contains(nameof(MainViewModel.ShellStatus), raised);
                Assert.Equal("Scan complete — 2 finding(s)", main.ShellStatus);
            }
            finally { TryDelete(tmp); }
        });
    }

    [Fact]
    public void GlobalSearch_OpensAdSearch_WithTheTerm_AsNameSearch()
    {
        ViewSmokeTests.OnSta(() =>
        {
            var tmp = Directory.CreateTempSubdirectory("dh-r2-").FullName;
            try
            {
                var main = UiPreviewTests.BuildBareMain(tmp);
                // AD Search was left in raw LDAP mode — a title-bar term must never run as a filter
                main.AdSearch.SelectedMode = main.AdSearch.Modes.Single(m => m.Mode == SearchMode.Ldap);
                main.GlobalSearchText = "  user:richter ";

                main.GlobalSearchCommand.ExecuteAsync(null).GetAwaiter().GetResult();

                Assert.Same(main.AdSearch, main.CurrentView);
                Assert.Equal("user:richter", main.AdSearch.Query);
                Assert.Equal(SearchMode.Name, main.AdSearch.SelectedMode.Mode);
                Assert.False(main.AdSearch.IsLdapMode);
                Assert.Equal("", main.GlobalSearchText);
            }
            finally { TryDelete(tmp); }
        });
    }

    [Fact]
    public void GlobalSearch_EmptyBox_OnlyOpensAdSearch()
    {
        ViewSmokeTests.OnSta(() =>
        {
            var tmp = Directory.CreateTempSubdirectory("dh-r2-").FullName;
            try
            {
                var main = UiPreviewTests.BuildBareMain(tmp);
                main.AdSearch.Query = "kept";
                main.GlobalSearchText = "   ";

                main.GlobalSearchCommand.ExecuteAsync(null).GetAwaiter().GetResult();

                Assert.Same(main.AdSearch, main.CurrentView);
                Assert.Equal("kept", main.AdSearch.Query);
            }
            finally { TryDelete(tmp); }
        });
    }

    // ── MainWindow.xaml structure ────────────────────────────────────────────

    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static List<XElement> NavButtons(XDocument doc) => doc.Descendants()
        .Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Style") == "{StaticResource SidebarNavButton}")
        .ToList();

    // H1: all 16 pages stay reachable — one entry per Show*Command of MainViewModel, none merged
    [Fact]
    public void Sidebar_HasOneEntryPerPage_All16()
    {
        var nav = NavButtons(MainWindowXaml());
        var commands = nav.Select(b => (string?)b.Attribute("Command")).ToList();
        var pages = typeof(MainViewModel).GetProperties()
            .Where(p => p.Name.StartsWith("Show", StringComparison.Ordinal) && p.Name.EndsWith("Command", StringComparison.Ordinal))
            .Select(p => $"{{Binding {p.Name}}}").ToList();

        Assert.Equal(16, pages.Count);   // denominator: the 16 views of the app
        Assert.Equal(16, nav.Count);
        Assert.Equal(pages.OrderBy(c => c), commands.OrderBy(c => c));
        // every entry has an accessible name (its label), and the labels are unique
        var names = nav.Select(b => (string?)b.Attribute(XName.Get("AutomationProperties.Name"))).ToList();
        Assert.DoesNotContain(null, names);
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    // H1: groups follow the admin's path; Settings is pinned outside the scrolling list
    [Fact]
    public void Sidebar_GroupsInAdminOrder()
    {
        var doc = MainWindowXaml();
        var list = doc.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "NavItems");
        var sequence = list.Elements().Select(e => e.Name.LocalName == "TextBlock"
            ? "# " + (string?)e.Attribute("Text")
            : (string?)e.Attribute(XName.Get("AutomationProperties.Name"))).ToList();

        Assert.Equal(new[]
        {
            "# OVERVIEW", "Dashboard", "Findings",
            "# INVESTIGATE", "AD Search", "Recent Changes",
            "# IDENTITIES", "Users", "Groups", "Domain Admins", "Privileged Groups", "Password Expiry", "Data Quality",
            "# INFRASTRUCTURE", "Computers", "Domain Controllers", "Organizational Units", "Group Policy", "Domain Trusts",
        }, sequence);
        Assert.Equal(16, NavButtons(doc).Count(b => !b.Ancestors().Contains(list)) + sequence.Count(s => !s!.StartsWith('#')));
    }

    // N3: one icon set — every entry has its own geometry icon (no emoji, no shared symbol)
    [Fact]
    public void Sidebar_EveryEntryHasItsOwnGeometryIcon()
    {
        var nav = NavButtons(MainWindowXaml());
        var icons = nav.Select(b => b.Descendants().Where(e => e.Name.LocalName == "ContentControl")
                                     .Select(e => (string?)e.Attribute("Content")).SingleOrDefault()).ToList();
        Assert.DoesNotContain(null, icons);
        Assert.All(icons, i => Assert.Matches(@"^\{StaticResource Icon\w+\}$", i));
        Assert.Equal(icons.Count, icons.Distinct().Count());

        var text = File.ReadAllText(MainWindowPath());
        Assert.False(text.Any(char.IsSurrogate), "MainWindow.xaml still contains emoji (surrogate pairs)");
        Assert.DoesNotContain("⊞", text);
    }

    // N2: the product name appears once (title bar), no third name
    [Fact]
    public void Branding_Once()
    {
        var doc = MainWindowXaml();
        var brand = doc.Descendants().Where(e => (string?)e.Attribute("Text") == "DirHealth").ToList();
        Assert.Single(brand);
        Assert.DoesNotContain("AD Health Monitor", File.ReadAllText(MainWindowPath()));
        // and it sits in the title bar, not in the sidebar
        Assert.DoesNotContain(brand[0].Ancestors(), a => (string?)a.Attribute("Background") == "{DynamicResource SidebarBackgroundBrush}");
    }

    // Tokens only: no fixed colours, no type below 11 px, dark context menus (R1 rules)
    [Fact]
    public void MainWindow_UsesTokens_NotFixedColours()
    {
        var text = File.ReadAllText(MainWindowPath());
        Assert.Empty(Regex.Matches(text, @"""#[0-9A-Fa-f]{6,8}""").Select(m => m.Value));
        foreach (Match m in Regex.Matches(text, @"FontSize=""(\d+(\.\d+)?)"""))
            Assert.True(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 11, m.Value);

        var menus = MainWindowXaml().Descendants().Where(e => e.Name.LocalName == "ContextMenu").ToList();
        Assert.NotEmpty(menus);   // the title-bar search has one (TextBox default menu would be white)
        Assert.All(menus, m => Assert.Equal("{StaticResource DarkContextMenu}", (string?)m.Attribute("Style")));
    }

    // Ctrl+K and F5 are wired to the shell commands
    [Fact]
    public void Shortcuts_CtrlK_FocusesSearch_F5_RunsTheGlobalScan()
    {
        var keys = MainWindowXaml().Descendants().Where(e => e.Name.LocalName == "KeyBinding").ToList();
        Assert.Contains(keys, k => (string?)k.Attribute("Key") == "K" && (string?)k.Attribute("Modifiers") == "Control"
                                   && ((string?)k.Attribute("Command"))!.Contains("FocusSearchCommand"));
        Assert.Contains(keys, k => (string?)k.Attribute("Key") == "F5" && (string?)k.Attribute("Command") == "{Binding RunScanCommand}");
        Assert.Contains(keys, k => (string?)k.Attribute("Key") == "Return" && (string?)k.Attribute("Command") == "{Binding GlobalSearchCommand}");
    }

    // ── icon set (Resources/Icons.xaml) ──────────────────────────────────────

    [Fact]
    public void Icons_AllParse_AndFitTheirBox()
    {
        var problems = new List<string>();
        var count = 0;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var keys = XDocument.Load(Path.Combine(DesktopDir(), "Resources", "Icons.xaml")).Root!.Elements()
                .Select(e => (string?)e.Attribute(X + "Key")).Where(k => k is not null).ToList();
            foreach (var key in keys)
            {
                count++;
                if (Application.Current.TryFindResource(key) is not Geometry g) { problems.Add($"{key}: not a geometry"); continue; }
                var b = g.Bounds;
                if (b.IsEmpty || b.Width < 4 || b.Height < 4) problems.Add($"{key}: bounds {b} too small/empty");
                if (b.Left < 0 || b.Top < 0 || b.Right > 24 || b.Bottom > 24) problems.Add($"{key}: bounds {b} outside the 24 × 24 box");
            }
        });
        Assert.True(count >= 17, $"only {count} icons");   // denominator: one per page (16) + Run scan
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Icons_UsedByTheShell_AllExist()
    {
        var defined = XDocument.Load(Path.Combine(DesktopDir(), "Resources", "Icons.xaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(X + "Key")).ToHashSet();
        var used = Regex.Matches(File.ReadAllText(MainWindowPath()), @"StaticResource (Icon\w+)")
            .Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(used.Count >= 17, $"only {used.Count} icons used");
        Assert.All(used, u => Assert.Contains(u, defined));
    }

    private static XDocument MainWindowXaml() => XDocument.Load(MainWindowPath());
    private static string MainWindowPath() => Path.Combine(DesktopDir(), "MainWindow.xaml");

    private static string DesktopDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DirHealth.Desktop")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DirHealth.Desktop");
    }

    internal static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
    }
}

// Shell layout guard (R2) — part of UiPreviewTests so it reuses the real shell builder and scenes.
public partial class UiPreviewTests
{
    /// <summary>Version shown in the preview title bar: the app's own (polish P2 — one version source, AppInfo).</summary>
    internal static readonly string PreviewVersion = DirHealth.Desktop.Core.AppInfo.Version;

    /// <summary>MainViewModel with real VMs and no AD at all: AD Search has no searcher, so a search
    /// returns at once; stores write to <paramref name="tmp"/>.</summary>
    internal static MainViewModel BuildBareMain(string tmp)
    {
        var connector  = new AdConnector { Domain = "contoso.local", Username = @"CONTOSO\adm.jwagner" };
        var scanner    = new AdScanner(connector);
        var exceptions = new ExceptionStore(Path.Combine(tmp, "exceptions.json"));
        var wmi        = new FakeWmi();
        return new MainViewModel(
            new DashboardViewModel(scanner, exceptions, new ScoreHistoryStore(Path.Combine(tmp, "history.json"))),
            new FindingsViewModel(exceptions, new AcknowledgeStore(Path.Combine(tmp, "acknowledged.json"))),
            new SettingsViewModel(connector, Path.Combine(tmp, "credentials.dat")),
            new AdSearchViewModel(),
            new ComputerBrowserViewModel(null!, new ComputerDetailViewModel(wmi)),
            new UserBrowserViewModel(null!, new UserDetailViewModel(null)),
            new OuBrowserViewModel(null!),
            new GroupManagerViewModel(null!),
            new PasswordReportViewModel(null!, _ => Task.FromResult(new List<DirHealth.Desktop.Core.AD.Models.AdUser>())),
            new DomainAdminsViewModel(null!),
            new DcInventoryViewModel(null!),
            new PrivilegedGroupsViewModel(null!),
            new DomainTrustViewModel(null!),
            new TimelineViewModel(null!),
            new GpoBrowserViewModel(null!),
            new DataQualityViewModel(null!));
    }

    // 1280×800 and 1100×700 are the supported sizes; 960×560 is the window's minimum (Polish P1,
    // was 900×600 in N8) — at the minimum the sidebar scrolls, so that is where "active entry always
    // visible" really gets tested.
    private static readonly (int W, int H)[] ShellSizes = [(1280, 800), (1100, 700), (960, 560)];

    [Fact]
    public void Shell_SearchRunScanAndActiveEntry_Visible_AtAllSizes()
    {
        var problems = new List<string>();
        var scrolledAtMinimum = false;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-r2-layout-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                var navStyle = (Style)Application.Current.FindResource("SidebarNavButton");

                foreach (var (w, h) in ShellSizes)
                {
                    Show(app, shell, new Scene("dashboard", m.Dashboard), w, h);

                    // title-bar elements, told apart from page content by their bindings
                    var search = Find<SearchBox>(shell, s => s.Placeholder.StartsWith("Search AD", StringComparison.Ordinal)).SingleOrDefault();
                    if (search is null) problems.Add($"title-bar search {w}x{h}: missing");
                    else CheckVisible(shell, search, shell, $"title-bar search {w}x{h}", problems);

                    var run = Find<Button>(shell, b => ReferenceEquals(b.Command, m.RunScanCommand)).SingleOrDefault();
                    if (run is null) problems.Add($"Run scan {w}x{h}: no button bound to MainViewModel.RunScanCommand");
                    else
                    {
                        CheckVisible(shell, run, shell, $"Run scan {w}x{h}", problems);
                        if (AutomationProperties.GetName(run) != "Run scan") problems.Add($"Run scan {w}x{h}: accessible name '{AutomationProperties.GetName(run)}'");
                    }

                    var version = Find<TextBlock>(shell, t => t.Text == $"v{PreviewVersion}").SingleOrDefault();
                    if (version is null) problems.Add($"version {w}x{h}: 'v{PreviewVersion}' not shown");
                    else CheckVisible(shell, version, shell, $"version {w}x{h}", problems);

                    // all 16 entries at the supported sizes (the existing H1 guard checks the same; here
                    // also at 1280×800 after the regrouping)
                    var nav = Find<Button>(shell, b => ReferenceEquals(b.Style, navStyle)).ToList();
                    if (nav.Count != 16) problems.Add($"sidebar {w}x{h}: {nav.Count} entries, expected 16");
                    if (w >= 1100)
                        foreach (var b in nav)
                            CheckVisible(shell, b, shell, $"sidebar entry '{AutomationProperties.GetName(b)}' {w}x{h}", problems);

                    // active entry visible: last entry of the list, then back to the first
                    foreach (var (scene, label) in new[] { (new Scene("trusts", m.DomainTrust), "Domain Trusts"),
                                                           (new Scene("dashboard", m.Dashboard), "Dashboard") })
                    {
                        Show(app, shell, scene, w, h);
                        var active = nav.Where(b => b.Tag is true).ToList();
                        if (active.Count != 1 || AutomationProperties.GetName(active[0]) != label)
                        {
                            problems.Add($"active entry {label} {w}x{h}: {active.Count} active ({string.Join(", ", active.Select(AutomationProperties.GetName))})");
                            continue;
                        }
                        CheckVisible(shell, active[0], shell, $"active entry '{label}' {w}x{h}", problems);
                    }

                    if ((w, h) == (960, 560))
                    {
                        var sv = Find<ScrollViewer>(shell, s => s.Name == "NavScroll").Single();
                        scrolledAtMinimum = sv.ScrollableHeight > 0;
                    }
                }
            }
            finally { RedesignR2Tests.TryDelete(tmp); }
        });
        // denominator: at 960×560 the list must really scroll, otherwise the "active entry" check
        // above proved nothing about BringIntoView
        Assert.True(scrolledAtMinimum, "sidebar does not scroll at 960×560 — the active-entry check is vacuous there");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
