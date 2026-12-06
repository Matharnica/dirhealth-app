using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.Views.Findings;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Story R4 (design review 2026-12-06: H2, H3, M2): the findings workspace — short titles from the
/// catalog, sort/group/search of the list, the severity entry point for the dashboard, the finding
/// card without repeated texts and in the new order, the exception form's error state, one export
/// for the page and the dark context menus.
/// What it does NOT check: the look (03/04-findings-*.png, human review), real mouse/keyboard input,
/// the GridSplitter drag, the DatePicker drop-down.
/// </summary>
[Collection(WpfUiCollection.Name)]
public sealed class RedesignR4Tests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("dh-r4-");
    public void Dispose() => _dir.Delete(recursive: true);
    private string P(string name) => Path.Combine(_dir.FullName, name);

    private FindingsViewModel Vm() =>
        new(new ExceptionStore(P("exceptions.json")), new AcknowledgeStore(P("acknowledged.json")));

    private static AdFinding Finding(string category, FindingSeverity sev, int objects, string? title = null)
    {
        var rule = FindingCatalog.Get(category);
        var objs = Enumerable.Range(0, objects).Select(i => new AffectedObject
        {
            Name = $"user{i:D2}", Type = AffectedObjectType.User, Sid = $"S-1-5-21-1-2-3-{1000 + i}",
            DistinguishedName = $"CN=user{i:D2},OU=Staff,DC=contoso,DC=local",
        }).ToList();
        return new AdFinding
        {
            Category = category, Severity = sev, Count = objs.Count, Objects = objs,
            Title = title ?? $"{objects} {category}", Description = rule?.What ?? "",
        };
    }

    private static List<AdFinding> Sample() =>
    [
        Finding("InactiveUsers",          FindingSeverity.Low,      34),
        Finding("KerberoastableAccounts", FindingSeverity.High,      3),
        Finding("PasswordNotRequired",    FindingSeverity.Critical,  1),
        Finding("ComputersWithoutLaps",   FindingSeverity.High,     28),
        Finding("KrbtgtPasswordOld",      FindingSeverity.Medium,    1),
    ];

    private static readonly Dictionary<string, int> Points = new()
    {
        ["InactiveUsers"] = 9, ["KerberoastableAccounts"] = 20, ["PasswordNotRequired"] = 4,
        ["ComputersWithoutLaps"] = 12, ["KrbtgtPasswordOld"] = 0,
    };

    // ── catalog: short titles (display text only) ────────────────────────────

    [Fact]
    public void Catalog_EveryRule_HasAShortTitle_AtMost60Chars_Unique_NoRawKey()
    {
        var problems = new List<string>();
        foreach (var r in FindingCatalog.All)
        {
            if (string.IsNullOrWhiteSpace(r.ShortTitle)) problems.Add($"{r.Category}: no short title");
            else if (r.ShortTitle.Length > 60) problems.Add($"{r.Category}: {r.ShortTitle.Length} chars");
            if (r.ShortTitle == r.Category || r.ShortTitle == r.RuleId) problems.Add($"{r.Category}: short title is a raw identifier");
        }
        var dupes = FindingCatalog.All.GroupBy(r => r.ShortTitle, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key);
        problems.AddRange(dupes.Select(d => $"duplicate short title '{d}'"));
        // no orphan entry: a renamed category would otherwise silently lose its short title
        problems.AddRange(FindingCatalog.ShortTitleCategories.Where(c => FindingCatalog.Get(c) is null).Select(c => $"orphan short title for '{c}'"));
        Assert.Equal(56, FindingCatalog.All.Count);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── list: rows, order, grouping, search ─────────────────────────────────

    [Fact]
    public void ListItem_ShowsShortTitle_FullTitleKept_CountPointsAndExceptionState()
    {
        var f = Finding("KerberoastableAccounts", FindingSeverity.High, 3, "3 Kerberoastable Account(s)");
        var item = new FindingListItem(f, _ => 20);
        Assert.Equal("Kerberoastable user accounts", item.ShortTitle);
        Assert.Equal("3 Kerberoastable Account(s)", item.Title);
        Assert.Equal("3 objects", item.CountText);
        Assert.Equal("+20 pts", item.PointsText);
        Assert.Equal(Tone.High, item.SeverityTone);
        Assert.Equal("", item.ExceptionText);

        f.Objects[0].Exception = ExceptionState.Active;
        Assert.Equal("1 excepted", item.ExceptionText);
        f.IsAcknowledged = true;
        Assert.Equal("Excepted", item.ExceptionText);

        Assert.Equal("1 object", new FindingListItem(Finding("GuestEnabled", FindingSeverity.High, 1), _ => 0).CountText);
        Assert.Equal("", new FindingListItem(f, _ => 0).PointsText);
        // a category the catalog does not know (newer cache): its own title, never the raw key
        var unknown = new FindingListItem(new AdFinding { Category = "SomethingNew", Title = "Something new" }, _ => 0);
        Assert.Equal("Something new", unknown.ShortTitle);
    }

    [Fact]
    public void Sort_BySeverity_ByPoints_ByCount_AndGroupedBySeverity()
    {
        var vm = Vm();
        vm.PointsFor = c => Points[c];
        vm.LoadFindings(Sample());
        string[] Order() => vm.FilteredFindings.Select(f => f.Category).ToArray();

        Assert.Equal(FindingsViewModel.SortSeverity, vm.SortBy);
        Assert.Equal(FindingSeverity.Critical, vm.FilteredFindings[0].Severity);
        Assert.Equal(new[] { FindingSeverity.Critical, FindingSeverity.High, FindingSeverity.High, FindingSeverity.Medium, FindingSeverity.Low },
                     vm.FilteredFindings.Select(f => f.Severity).ToArray());

        vm.SortBy = FindingsViewModel.SortPoints;
        Assert.Equal(new[] { "KerberoastableAccounts", "ComputersWithoutLaps", "InactiveUsers", "PasswordNotRequired", "KrbtgtPasswordOld" }, Order());

        vm.SortBy = FindingsViewModel.SortCount;
        Assert.Equal(new[] { "InactiveUsers", "ComputersWithoutLaps", "KerberoastableAccounts", "PasswordNotRequired", "KrbtgtPasswordOld" }, Order());

        // grouped: each severity forms one block (Critical → Low), the chosen order inside it
        vm.SortBy = FindingsViewModel.SortPoints;
        vm.GroupBySeverity = true;
        Assert.Equal(new[] { "PasswordNotRequired", "KerberoastableAccounts", "ComputersWithoutLaps", "KrbtgtPasswordOld", "InactiveUsers" }, Order());
        Assert.Equal(vm.FilteredFindings.Select(f => f.Category), vm.FindingItems.Select(i => i.Finding.Category));
    }

    [Fact]
    public void Search_MatchesTitleShortTitleAndRuleId()
    {
        var vm = Vm();
        vm.LoadFindings(Sample());
        vm.FilterText = "dh-krb-001";
        Assert.Equal("KerberoastableAccounts", Assert.Single(vm.FilteredFindings).Category);
        vm.FilterText = "managed by laps";   // short title "Computers not managed by LAPS"
        Assert.Equal("ComputersWithoutLaps", Assert.Single(vm.FilteredFindings).Category);
        vm.FilterText = "  ";
        Assert.Equal(5, vm.FilteredFindings.Count);
        Assert.Equal("5 findings", vm.ListSummary);
        vm.SeverityFilter = "High";
        Assert.Equal("2 of 5 findings shown", vm.ListSummary);
    }

    // The rows are stable per finding: filtering or re-sorting keeps the selection of the list
    [Fact]
    public void ListRows_AreStable_SelectionFollowsSelectedFinding()
    {
        var vm = Vm();
        vm.LoadFindings(Sample());
        var row = vm.FindingItems.Single(i => i.Finding.Category == "KerberoastableAccounts");

        vm.SelectedFindingItem = row;
        Assert.Same(row.Finding, vm.SelectedFinding);
        vm.SortBy = FindingsViewModel.SortCount;
        vm.FilterText = "kerb";
        Assert.Same(row, Assert.Single(vm.FindingItems));
        Assert.Same(row, vm.SelectedFindingItem);

        vm.SelectedFinding = null;
        Assert.Null(vm.SelectedFindingItem);

        vm.LoadFindings(Sample());     // a new scan result gets new rows
        Assert.DoesNotContain(row, vm.FindingItems);
    }

    // R3 entry point: the dashboard's severity tiles open the list filtered to one severity
    [Fact]
    public void ShowSeverity_FiltersClearsSearchAndSelection()
    {
        var vm = Vm();
        vm.LoadFindings(Sample());
        vm.FilterText = "xyz";
        vm.SelectedFinding = vm.Findings[0];

        vm.ShowSeverity(FindingSeverity.High);
        Assert.Equal("High", vm.SeverityFilter);
        Assert.Equal("", vm.FilterText);
        Assert.Null(vm.SelectedFinding);
        Assert.All(vm.FilteredFindings, f => Assert.Equal(FindingSeverity.High, f.Severity));
        Assert.Equal(2, vm.FilteredFindings.Count);

        vm.ShowSeverity(null);
        Assert.Equal("All", vm.SeverityFilter);
        Assert.Equal(5, vm.FilteredFindings.Count);
    }

    // ── card texts: shown once ───────────────────────────────────────────────

    [Theory]
    // title = what, description = why (the preview data): only "why" remains, under its own heading
    [InlineData("W", "Y", "W", "Y", "", "", "Y")]
    // scan: count title, description = what (Checks19 default): observation dropped, what shown once
    [InlineData("3 X", "W", "W", "Y", "", "W", "Y")]
    // all different: everything once
    [InlineData("3 X", "D", "W", "Y", "D", "W", "Y")]
    // case/space differences count as repeats
    [InlineData("w ", "D", "W", "y", "D", "", "y")]
    [InlineData("T", "", "", "", "", "", "")]
    public void CardText_ShowsEveryTextOnce(string title, string desc, string what, string why,
                                            string expObservation, string expWhat, string expWhy)
    {
        var t = FindingCardText.Compose(title, desc, what, why);
        Assert.Equal(expObservation, t.Observation);
        Assert.Equal(expWhat, t.What);
        Assert.Equal(expWhy, t.Why);
    }

    [Fact]
    public void Vm_CardTexts_FollowTheSelection()
    {
        var vm = Vm();
        var rule = FindingCatalog.Get("KerberoastableAccounts")!;
        var f = Finding("KerberoastableAccounts", FindingSeverity.High, 3, rule.What);
        f.Description = rule.Why;
        vm.LoadFindings([f]);
        vm.SelectedFinding = f;
        Assert.Equal("", vm.CardObservation);
        Assert.Equal("", vm.CardWhat);
        Assert.Equal(rule.Why, vm.CardWhy);
        Assert.Equal("High", vm.SelectedSeverityText);
        Assert.Equal(Tone.High, vm.SelectedSeverityTone);
    }

    // ── exception form: error state (input.error) ────────────────────────────

    [Fact]
    public void AddException_WithoutReason_MarksTheReasonField_TypingClearsIt()
    {
        var vm  = Vm();
        var f   = Finding("AsRepRoasting", FindingSeverity.High, 1);
        vm.LoadFindings([f]);
        vm.SelectedFinding = f;
        vm.ObjectsTable.SelectedItem = f.Objects[0];
        Assert.False(vm.HasErrors);

        vm.AddExceptionCommand.Execute(null);
        Assert.True(vm.HasErrors);
        Assert.Equal("A reason is required.", vm.ExceptionReasonError);
        Assert.Equal(new[] { "A reason is required." }, vm.GetErrors(nameof(FindingsViewModel.ExceptionReason)).Cast<string>());
        Assert.Empty(vm.GetErrors(nameof(FindingsViewModel.ExceptionExpiry)).Cast<string>());
        Assert.Equal("A reason is required.", vm.StatusMessage);   // unchanged behaviour

        vm.ExceptionReason = "legacy client, ticket 4711";
        Assert.False(vm.HasErrors);
        Assert.Equal("", vm.ExceptionReasonError);

        // a date in the past marks the date field, not the reason
        vm.ExceptionExpiry = DateTime.Today.AddDays(-2);
        vm.AddExceptionCommand.Execute(null);
        Assert.Equal("", vm.ExceptionReasonError);
        Assert.Equal("The expiry date must be in the future.", vm.ExceptionExpiryError);
        vm.ExceptionExpiry = DateTime.Today.AddDays(30);
        Assert.False(vm.HasErrors);

        vm.AddExceptionCommand.Execute(null);
        Assert.True(f.Objects[0].IsExcepted);
        Assert.False(vm.HasErrors);
        Assert.Empty(vm.FindingItems);                      // fully excepted → hidden by default
        vm.ShowAcknowledged = true;
        Assert.Equal("Excepted", vm.FindingItems.Single().ExceptionText);
    }

    // ── view ─────────────────────────────────────────────────────────────────

    // 04-findings-card-full: every section exactly once, in the R4 order; no raw rule key in the UI;
    // one export for the page; the objects table's own export hidden.
    [Fact]
    public void View_Card_EverySectionOnce_InOrder_NoRawKeys_OneExport()
    {
        var problems = new List<string>();
        Run(() =>
        {
            var vm   = Vm();
            var rule = FindingCatalog.Get("KerberoastableAccounts")!;
            var list = Sample();
            var kerb = list.Single(f => f.Category == "KerberoastableAccounts");
            kerb.Title = rule.What;           // as in the preview data: title = what, description = why
            kerb.Description = rule.Why;
            vm.PointsFor = c => Points.GetValueOrDefault(c);
            vm.LoadFindings(list);
            vm.SelectedFinding = kerb;
            var view = Laid(new FindingsView { DataContext = vm }, 1280, 2000);

            var texts = Find<TextBlock>(view).Where(t => Visible(t, view) && t.ActualHeight > 0).ToList();
            int Count(string s) => texts.Count(t => t.Text == s);
            // polish P2: the exception form is folded away until "Add exception…" (PolishContentTests)
            string[] sections = ["WHY IT MATTERS", "AFFECTED OBJECTS", "HOW TO FIX",
                                 "FIX (POWERSHELL)", "RISK AND UNDO", "UNDO", "REFERENCES"];
            foreach (var s in sections.Append(rule.What).Append(rule.Why).Append(rule.HowToFix))
                if (Count(s) != 1) problems.Add($"'{s}' shown {Count(s)}×, expected once");

            double Top(string s) => texts.First(t => t.Text == s).TransformToAncestor(view).Transform(new Point()).Y;
            var order = new[] { rule.What, "WHY IT MATTERS", "AFFECTED OBJECTS", "HOW TO FIX", "RISK AND UNDO", "REFERENCES" };
            if (problems.Count == 0)
                for (var i = 1; i < order.Length; i++)
                    if (Top(order[i - 1]) >= Top(order[i])) problems.Add($"'{order[i - 1]}' is not above '{order[i]}'");

            var raw = texts.Where(t => FindingCatalog.All.Any(r => t.Text.Contains(r.Category, StringComparison.Ordinal)))
                           .Select(t => t.Text).ToList();
            problems.AddRange(raw.Select(r => $"raw rule key in the UI: '{r}'"));

            if (Find<SplitButton>(view).Count() != 1) problems.Add("expected exactly one export split button");
            var tableExports = Find<Button>(view).Count(b => AutomationProperties.GetName(b) == "Export table" && Visible(b, view));
            if (tableExports != 0) problems.Add($"objects table still shows its own export ({tableExports})");
            if (Find<ListBox>(view).Single(l => l.Name == "FindingsList").Items.Count != 5) problems.Add("list does not show the 5 findings");
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // M2: the page's split button covers the findings exports and the objects table exports
    [Fact]
    public void View_ExportMenu_HasFindingsAndObjectExports()
    {
        Run(() =>
        {
            var vm = Vm();
            var list = Sample();
            vm.LoadFindings(list);
            vm.SelectedFinding = list[1];
            var view  = Laid(new FindingsView { DataContext = vm }, 1280, 800);
            var split = Find<SplitButton>(view).Single();
            Assert.Same(vm.ExportCsvCommand, split.Command);
            Assert.True(split.OpenDropDown());
            try
            {
                Pump();
                var menu = split.ContextMenu!;
                Assert.Same(Application.Current.FindResource("DarkContextMenu"), menu.Style);
                var commands = menu.Items.OfType<MenuItem>().Select(i => i.Command).Where(c => c is not null).ToList();
                Assert.Contains(vm.ExportPdfCommand, commands);
                Assert.Contains(vm.ObjectsTable.ExportFilteredCommand, commands);
                Assert.Contains(vm.ObjectsTable.ExportAllCommand, commands);
                Assert.Contains(vm.ObjectsTable.ExportXlsxFilteredCommand, commands);
                Assert.Contains(vm.ObjectsTable.ExportXlsxAllCommand, commands);
            }
            finally { split.ContextMenu!.IsOpen = false; }
        });
    }

    // The copy menu of the affected-objects table (shared DataTable) is dark inside this view
    [Fact]
    public void View_ObjectsTableContextMenu_IsDark()
    {
        Run(() =>
        {
            var vm = Vm();
            var list = Sample();
            vm.LoadFindings(list);
            vm.SelectedFinding = list[1];
            var view = Laid(new FindingsView { DataContext = vm }, 1280, 800);
            var grid = Find<DataGrid>((DependencyObject)view.FindName("ObjectsTable")).Single();
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));   // the view is never shown here
            var dark = Application.Current.FindResource("DarkContextMenu");
            Assert.Same(dark, grid.ContextMenu!.Style);
            // the split button's menu keeps its own style reference (not overwritten)
            Assert.NotEqual(DependencyProperty.UnsetValue, Find<SplitButton>(view).Single().ContextMenu!.ReadLocalValue(FrameworkElement.StyleProperty));
        });
    }

    // Group by severity: the list shows one group per severity, switched by the VM flag
    [Fact]
    public void View_GroupBySeverity_TogglesGroups()
    {
        Run(() =>
        {
            var vm = Vm();
            vm.LoadFindings(Sample());
            var view = Laid(new FindingsView { DataContext = vm }, 1280, 800);
            var list = Find<ListBox>(view).Single(l => l.Name == "FindingsList");
            Assert.Null(list.Items.Groups);
            vm.GroupBySeverity = true;
            Pump();
            Assert.Equal(new[] { "Critical", "High", "Medium", "Low" },
                         list.Items.Groups!.Cast<CollectionViewGroup>().Select(g => (string)g.Name).ToArray());
            vm.GroupBySeverity = false;
            Pump();
            Assert.True(list.Items.Groups is null || list.Items.Groups.Count == 0);
        });
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static void Run(Action a) => ViewSmokeTests.OnSta(() => { ViewSmokeTests.EnsureResources(); a(); });

    private static T Laid<T>(T e, int w, int h) where T : FrameworkElement
    {
        var host = new Border { Child = e, Width = w, Height = h };
        for (var i = 0; i < 3; i++)
        {
            host.Measure(new Size(w, h));
            host.Arrange(new Rect(0, 0, w, h));
            host.UpdateLayout();
            Pump();
        }
        return e;
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static bool Visible(DependencyObject e, DependencyObject root)
    {
        for (var p = e; p is not null && !ReferenceEquals(p, root); p = VisualTreeHelper.GetParent(p))
            if (p is UIElement u && u.Visibility != Visibility.Visible) return false;
        return true;
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Find<T>(child)) yield return d;
        }
    }
}
