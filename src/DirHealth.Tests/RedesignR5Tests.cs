using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Checks;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.ViewModels.Tables;
using DirHealth.Desktop.Views.Shared;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// R5 — list views (design review 2026-12-06 §4 R5; M2, M4–M10, N7, N9, H4): status chips in table
/// columns, KPI figures and data state from the loaded rows, Expired apart from Expiring, OU tree,
/// data quality order/levels, neutral Domain Admins hint, dark table menus. The layout check of the
/// rendered list pages is the <see cref="UiPreviewTests"/> part at the end of this file.
/// What it does NOT check: the look of chips/tiles (human review of the preview PNGs), behaviour after
/// a real AD load (no AD here — rows are set directly), context menus while open (popups).
/// </summary>
[Collection(WpfUiCollection.Name)]
public class RedesignR5Tests
{
    // ── chip mappings (M5, M6) ───────────────────────────────────────────────

    [Theory]
    [InlineData(-4,  "Expired 4 d ago", Tone.Critical)]
    [InlineData(0,   "Expires today",   Tone.High)]
    [InlineData(1,   "in 1 day",        Tone.High)]
    [InlineData(13,  "in 13 days",      Tone.High)]
    [InlineData(14,  "in 14 days",      Tone.Warn)]
    [InlineData(29,  "in 29 days",      Tone.Warn)]
    [InlineData(30,  "in 30 days",      Tone.Neutral)]
    [InlineData(60,  "in 60 days",      Tone.Ok)]
    public void PasswordExpiry_ExpiredIsNotExpiring(int days, string text, Tone tone) =>
        Assert.Equal(new CellChip(text, tone), CellChips.PasswordExpiry(days));

    [Fact]
    public void PasswordExpiry_NoValue_NoChip()
    {
        Assert.Null(CellChips.PasswordExpiry(null));
        // user list: only an expired password gets a chip, the day count stays plain
        Assert.Null(CellChips.ExpiredOnly(12));
        Assert.Null(CellChips.ExpiredOnly(null));
        Assert.Equal(Tone.Critical, CellChips.ExpiredOnly(-1)!.Value.Kind);
    }

    [Fact]
    public void StatusChips_TextAlwaysSaysWhat_ColourOnlyHowNotable()
    {
        Assert.Equal(new CellChip("Disabled", Tone.Warn), CellChips.Enabled(false));
        Assert.Null(CellChips.Enabled(true));   // polish P2: the normal state has no chip
        Assert.Equal(Tone.High, CellChips.EndOfLife(true)!.Value.Kind);
        Assert.Null(CellChips.EndOfLife(false));
        Assert.Equal(Tone.Warn, CellChips.GpoStatus("Orphaned")!.Value.Kind);
        Assert.Null(CellChips.GpoStatus("Active"));   // polish P2: the normal state has no chip
        Assert.Equal(Tone.Warn, CellChips.TrustType("Downlevel (NT4)")!.Value.Kind);
        Assert.Null(CellChips.TrustType("AD / Kerberos"));
        Assert.Equal(Tone.Failed, CellChips.PrivilegedStatus("Not found: no such SID")!.Value.Kind);
        Assert.Null(CellChips.PrivilegedStatus(""));
        Assert.Equal(Tone.Info, CellChips.MemberType("Group")!.Value.Kind);
        Assert.Null(CellChips.MemberType("User"));
        Assert.Equal(Tone.Failed, CellChips.ExpiryStatus(new AdUser { PasswordExpiryState = CheckLogic.PasswordExpiryState.Unreadable })!.Value.Kind);
        Assert.Equal(Tone.Warn, CellChips.ExpiryStatus(new AdUser { PasswordExpiryState = CheckLogic.PasswordExpiryState.NoExpiry })!.Value.Kind);
        Assert.Null(CellChips.ExpiryStatus(new AdUser { PasswordExpiryState = CheckLogic.PasswordExpiryState.Expires }));
    }

    [Fact]
    public void ChipColumns_AreGridOnly_ExportTextUnchanged()
    {
        var enabled = Assert.Single(UserColumns.Grid, c => c.Header == "Enabled");
        Assert.True(ChipColumns.IsChipColumn(enabled));
        Assert.False(ChipColumns.IsChipColumn(UserColumns.Grid[0]));
        // export still writes the raw value, not the chip text
        Assert.Equal("FALSE", enabled.ExportValue(new AdUser { IsEnabled = false }));
        Assert.Equal(new CellChip("Disabled", Tone.Warn), ChipColumns.For(enabled, new AdUser { IsEnabled = false }));

        var expires = Assert.Single(ViewColumns.PasswordReport, c => c.Header == "Expires In (d)");
        Assert.Equal("-4", expires.ExportValue(new AdUser { DaysUntilPasswordExpiry = -4 }));
        Assert.Equal("DaysToExpiryColor", expires.ForegroundConverterKey);   // converter stays referenced
    }

    [Fact]
    public void ColumnHeaders_Unchanged_SoExportsStayTheSame()
    {
        Assert.Equal(["Display Name", "sAMAccountName", "Email", "Enabled", UserColumns.LastLogonHeader, "Password Last Set",
                      "Password Expires In (d)", "Password Expiry", "OU"], UserColumns.Grid.Select(c => c.Header));
        Assert.Equal(["Name", "Operating System", "OS Version", "Enabled", "Domain Controller", "End of Life",
                      UserColumns.LastLogonHeader, "OU"], ViewColumns.Computers.Select(c => c.Header));
        Assert.Equal(["Display Name", "Status", "Links", "Created", "Changed", "GUID"], ViewColumns.Gpos.Select(c => c.Header));
        Assert.Equal(["Type", "Name", "Action", "Changed (local)", "Distinguished Name"], ViewColumns.RecentChanges.Select(c => c.Header));
    }

    [Fact]
    public void GpoGuid_ExportOnly_TooltipOnTheName()
    {
        var guid = Assert.Single(ViewColumns.Gpos, c => c.Header == "GUID");
        Assert.Null(guid.BindingPath);                                  // not in the grid (N7)
        Assert.Equal("{31B2F340}", guid.ExportValue(new AdGpo { Guid = "{31B2F340}" }));   // still exported
        Assert.Equal(nameof(AdGpo.Guid), ViewColumns.Gpos[0].ToolTipPath);
    }

    // ── data state line (M9) ─────────────────────────────────────────────────

    [Fact]
    public void DataState_CountAndIsoTime()
    {
        Assert.Equal("1 user", ListDataState.Describe(1, "user", DateTime.MinValue));
        Assert.Equal("1,204 users · read 2026-12-06 14:02",
            ListDataState.Describe(1204, "user", new DateTime(2026, 12, 6, 14, 2, 59)));
    }

    // ── KPI figures from the loaded rows ─────────────────────────────────────

    [Fact]
    public void Users_Kpis_FollowTheRows()
    {
        var vm = new UserBrowserViewModel(null!, null!);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Table.SetRows(
        [
            new AdUser { IsEnabled = true,  PasswordNeverExpires = true, LastLogon = DateTime.UtcNow.AddDays(-1) },
            new AdUser { IsEnabled = false, LastLogon = null },
            new AdUser { IsEnabled = true,  LastLogon = DateTime.UtcNow.AddDays(-200) },
        ]);
        Assert.Equal(3, vm.UserCount);
        Assert.Equal(2, vm.EnabledCount);
        Assert.Equal(1, vm.DisabledCount);
        Assert.Equal(1, vm.PasswordNeverExpiresCount);
        Assert.Equal(2, vm.InactiveCount);
        Assert.Contains(nameof(vm.InactiveCount), changed);   // tiles are told about new rows
        Assert.Equal("3 users", vm.DataState);
    }

    [Fact]
    public void Computers_Kpis_FollowTheRows()
    {
        var vm = new ComputerBrowserViewModel(null!, null!);
        vm.Table.SetRows(
        [
            new AdComputer { IsEnabled = true, IsEol = true, LastLogon = DateTime.UtcNow },
            new AdComputer { IsEnabled = false, LastLogon = null },
        ]);
        Assert.Equal((2, 1, 1, 1, 1), (vm.ComputerCount, vm.EnabledCount, vm.DisabledCount, vm.InactiveCount, vm.EolCount));
    }

    [Fact]
    public void Groups_Kpis_EmptyAndLargest()
    {
        var vm = new GroupManagerViewModel(null!);
        vm.Table.SetRows(
        [
            new AdGroup { Name = "A", MemberCount = 0 },
            new AdGroup { Name = "Big", MemberCount = 40 },
            new AdGroup { Name = "C", MemberCount = 3 },
        ]);
        Assert.Equal((3, 1, 40, "Big"), (vm.GroupCount, vm.EmptyCount, vm.LargestMemberCount, vm.LargestName));
    }

    [Fact]
    public async Task PasswordReport_ExpiredApartFromExpiring_AndLocalFilter()
    {
        var users = new List<AdUser>
        {
            new() { DisplayName = "Anna",  SamAccountName = "anna",  DaysUntilPasswordExpiry = -3 },
            new() { DisplayName = "Ben",   SamAccountName = "ben",   DaysUntilPasswordExpiry = 0 },
            new() { DisplayName = "Clara", SamAccountName = "clara", DaysUntilPasswordExpiry = 5 },
            new() { DisplayName = "David", SamAccountName = "david", DaysUntilPasswordExpiry = 20 },
        };
        var vm = new PasswordReportViewModel(null!, _ => Task.FromResult(users));
        await vm.LoadAsync();
        Assert.Equal((1, 2, 1, 3), (vm.ExpiredCount, vm.ExpiringSoonCount, vm.ExpiringLaterCount, vm.ExpiringCount));
        Assert.Contains("1 expired, 3 expiring", vm.StatusMessage);

        vm.ExpiredOnly = true;
        Assert.Equal(["Anna"], vm.Table.FilteredRows.Select(u => u.DisplayName));
        vm.ExpiredOnly  = false;
        vm.ExpiringOnly = true;
        vm.FilterText   = "cla";
        Assert.Equal(["Clara"], vm.Table.FilteredRows.Select(u => u.DisplayName));
        Assert.Contains("not yet expired only", vm.Table.FilterDescription!());
        Assert.Equal(4, vm.UserCount);   // KPIs count the loaded rows, not the filtered ones
    }

    [Fact]
    public void DomainAdmins_NeutralNotice_AndUnresolvedGroup()
    {
        var vm = new DomainAdminsViewModel(null!)
        {
            Group = new AdGroupDetail
            {
                Name = "Domain Admins", DistinguishedName = "CN=Domain Admins,CN=Users,DC=corp,DC=com",
                Members = [new() { ObjectType = "User" }, new() { ObjectType = "User" }, new() { ObjectType = "Group" }, new() { ObjectType = "Computer" }],
            },
        };
        Assert.Equal((4, 2, 1, 1), (vm.MemberCount, vm.UserMemberCount, vm.NestedGroupCount, vm.OtherMemberCount));
        Assert.True(vm.HasMembers);
        Assert.Equal("4 accounts have domain admin rights.", vm.MembersNotice);

        vm.Group = new AdGroupDetail { Name = "Domain Admins", Description = "not found by SID" };
        Assert.True(vm.IsUnresolved);
        Assert.False(vm.HasMembers);    // no "0 members" hint for a group that could not be read
    }

    [Fact]
    public void PrivilegedGroups_NotResolvedCounted_AndFilter()
    {
        var vm = new PrivilegedGroupsViewModel(null!)
        {
            Groups =
            [
                new() { Name = "Enterprise Admins", MemberCount = 1, Members = ["adm.root"] },
                new() { Name = "Schema Admins", MemberCount = 0 },
                new() { Name = "DnsAdmins", NotFoundReason = "not found" },
            ],
        };
        Assert.Equal((3, 1, 1, 1), (vm.GroupCount, vm.TotalMembers, vm.EmptyGroups, vm.NotFoundCount));
        vm.FilterText = "root";
        Assert.Equal(["adm.root"], vm.Table.FilteredRows.Select(r => r.Member));
    }

    [Fact]
    public void Trusts_Timeline_Gpos_LocalFilters()
    {
        var trusts = new DomainTrustViewModel(null!)
        {
            Trusts = [new() { Name = "old.local", TrustType = "Downlevel (NT4)" }, new() { Name = "fabrikam.com", TrustType = "AD / Kerberos" }],
        };
        Assert.Equal(1, trusts.DownlevelCount);
        trusts.FilterText = "fabri";
        Assert.Equal(["fabrikam.com"], trusts.Table.FilteredRows.Select(t => t.Name));

        var timeline = new TimelineViewModel(null!)
        {
            Changes = [new() { Name = "jdoe", ObjectType = "User", Action = "Created" }, new() { Name = "WS1", ObjectType = "Computer", Action = "Modified" }],
        };
        Assert.Equal((2, 1), (timeline.ChangeCount, timeline.ComputerChangeCount));
        timeline.FilterText = "ws";
        Assert.Equal(["WS1"], timeline.Table.FilteredRows.Select(c => c.Name));

        var gpos = new GpoBrowserViewModel(null!) { Gpos = [new() { DisplayName = "Default Domain Policy", Status = "Active" }, new() { DisplayName = "Old", Status = "Orphaned" }] };
        Assert.Equal((1, 1), (gpos.ActiveCount, gpos.OrphanedCount));
        gpos.FilterText = "orph";
        Assert.Equal(["Old"], gpos.Table.FilteredRows.Select(g => g.DisplayName));
    }

    // ── data quality (N9) ────────────────────────────────────────────────────

    [Fact]
    public void DataQuality_LowestFirst_LevelByThreshold()
    {
        var vm = new DataQualityViewModel(null!)
        {
            TotalUsers = 10,
            Attributes =
            [
                new() { AttributeName = "Email",      FilledCount = 10, TotalCount = 10 },
                new() { AttributeName = "Department", FilledCount = 3,  TotalCount = 10 },
                new() { AttributeName = "Title",      FilledCount = 7,  TotalCount = 10 },
            ],
        };
        Assert.Equal(["Department", "Title", "Email"], vm.Rows.Select(r => r.AttributeName));
        Assert.Equal([DataQualityLevel.Low, DataQualityLevel.Medium, DataQualityLevel.Good], vm.Rows.Select(r => r.Level));
        Assert.Equal((3, 1, "67%"), (vm.AttributeCount, vm.LowCount, vm.AverageLabel));
        Assert.Equal("Email", vm.Attributes![0].AttributeName);   // the export keeps the scanner's order
        Assert.Equal(DataQualityLevel.Low, DataQualityRow.LevelOf(59.9));
        Assert.Equal(DataQualityLevel.Good, DataQualityRow.LevelOf(90));
    }

    // ── OU tree (M8) ─────────────────────────────────────────────────────────

    private static List<AdOU> Ous() =>
    [
        new() { Name = "Berlin",  DistinguishedName = "OU=Berlin,DC=corp,DC=com" },
        new() { Name = "Users",   DistinguishedName = "OU=Users,OU=Berlin,DC=corp,DC=com", Description = "Staff" },
        new() { Name = "Laptops", DistinguishedName = "OU=Laptops,OU=Workstations,OU=Berlin,DC=corp,DC=com" },
        new() { Name = "Workstations", DistinguishedName = "OU=Workstations,OU=Berlin,DC=corp,DC=com" },
        new() { Name = "Hamburg", DistinguishedName = "OU=Hamburg,DC=corp,DC=com" },
        new() { Name = "Users",   DistinguishedName = "OU=Users,OU=Hamburg,DC=corp,DC=com" },
    ];

    [Fact]
    public void OuTree_ParentsFromDn_SortedAndTopLevelExpanded()
    {
        var roots = OuTree.Build(Ous());
        Assert.Equal(["Berlin", "Hamburg"], roots.Select(r => r.Name));
        Assert.Equal(["Users", "Workstations"], roots[0].Children.Select(c => c.Name));
        Assert.Equal("Laptops", roots[0].Children[1].Children.Single().Name);
        Assert.True(roots[0].IsExpanded);
        Assert.False(roots[0].Children[1].IsExpanded);
        Assert.Equal(3, OuTree.Levels(roots));
        Assert.Equal(6, roots.SelectMany(OuTree.Walk).Count());
    }

    [Theory]
    [InlineData("OU=Users,OU=Berlin,DC=corp,DC=com", "OU=Berlin,DC=corp,DC=com")]
    [InlineData(@"OU=Sales\, EMEA,OU=Berlin,DC=corp", "OU=Berlin,DC=corp")]
    [InlineData("DC=com", null)]
    public void OuTree_ParentDn_KeepsEscapedCommas(string dn, string? parent) =>
        Assert.Equal(parent, OuTree.ParentDn(dn));

    [Fact]
    public void OuTree_Filter_KeepsAncestors_AndExpands()
    {
        var all = Ous();
        var roots = OuTree.Build(all, [all[2]]);   // Laptops only
        var berlin = Assert.Single(roots);
        Assert.Equal("Berlin", berlin.Name);
        var ws = Assert.Single(berlin.Children);
        Assert.Equal("Workstations", ws.Name);
        Assert.True(berlin.IsExpanded && ws.IsExpanded);
        Assert.Equal("Laptops", Assert.Single(ws.Children).Name);
    }

    [Fact]
    public void OuBrowser_TreeFollowsTableAndSelection_NoCountsOnLoad()
    {
        var vm = new OuBrowserViewModel(null!);
        var ous = Ous();
        vm.Table.SetRows(ous);
        Assert.Equal(2, vm.TopLevelCount);
        Assert.Equal(3, vm.Levels);
        Assert.Equal(5, vm.NoDescriptionCount);
        Assert.False(vm.IsLoadingCounts);    // counts are not part of the list load (performance invariant)

        vm.Table.SelectedItem = ous[2];      // Laptops — e.g. from the preview or a restored selection
        var laptops = vm.TreeRoots.SelectMany(OuTree.Walk).Single(n => n.IsSelected);
        Assert.Same(ous[2], laptops.Ou);
        Assert.True(laptops.Parent!.IsExpanded);

        var hamburg = vm.TreeRoots[1];
        vm.SelectNode(hamburg);              // click in the tree goes through the table
        Assert.Same(hamburg.Ou, vm.Table.SelectedItem);

        vm.FilterText = "laptop";
        Assert.Equal(["Berlin"], vm.TreeRoots.Select(r => r.Name));
    }

    // ── shared table: dark menus and chip cells ──────────────────────────────

    [Fact]
    public void DataTable_ChipColumnsAndDarkMenus()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var table = new TableViewModel<AdComputer>("Computers", ViewColumns.Computers);
            table.SetRows([new AdComputer { Name = "WS1", IsEnabled = false, IsEol = true }]);
            var control = new DataTable { DataContext = table };
            control.Measure(new Size(1000, 400));
            control.Arrange(new Rect(0, 0, 1000, 400));
            control.UpdateLayout();

            var grid = (DataGrid)control.FindName("TableGrid");
            Assert.Equal(ViewColumns.Computers.Count(c => c.BindingPath is not null), grid.Columns.Count);
            Assert.IsType<DataGridTemplateColumn>(grid.Columns.Single(c => (string)c.Header == "Enabled"));
            Assert.IsType<DataGridTextColumn>(grid.Columns.Single(c => (string)c.Header == "Name"));
            Assert.Equal(nameof(AdComputer.IsEnabled), grid.Columns.Single(c => (string)c.Header == "Enabled").SortMemberPath);

            var dark = Application.Current.FindResource("DarkContextMenu");
            Assert.Same(dark, grid.ContextMenu.Style);
            var export = (Button)control.FindName("ExportButton");
            Assert.Same(dark, export.ContextMenu.Style);
            var headerMenu = (ContextMenu)grid.ColumnHeaderStyle.Setters.OfType<Setter>().Single(s => s.Property == FrameworkElement.ContextMenuProperty).Value;
            Assert.Same(dark, headerMenu.Style);
        });
    }

}

public partial class UiPreviewTests
{
    // ── R5 layout guard: every list page — title, both export parts, every KPI tile ──
    [Fact]
    public void R5_ListPages_TitleExportAndKpis_Visible_AtSupportedSizes()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-r5-layout-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                var pages = new (string View, BaseViewModel Vm, int Kpis, Action? Setup)[]
                {
                    ("UserBrowserView",       m.UserBrowser,      4, () => { m.UserBrowser.Table.SelectedItem = null; m.UserBrowser.ShowDetail = false; }),
                    ("ComputerBrowserView",   m.ComputerBrowser,  4, () => { m.ComputerBrowser.Table.SelectedItem = null; m.ComputerBrowser.ShowDetail = false; }),
                    ("GroupManagerView",      m.GroupManager,     3, null),
                    ("OuBrowserView",         m.OuBrowser,        7, null),   // 4 in the row + 3 counts of the selected OU
                    ("GpoBrowserView",        m.GpoBrowser,       4, null),
                    ("DomainAdminsView",      m.DomainAdmins,     4, null),
                    ("PrivilegedGroupsView",  m.PrivilegedGroups, 4, null),
                    ("DomainTrustView",       m.DomainTrust,      4, null),
                    ("TimelineView",          m.Timeline,         4, null),
                    ("PasswordReportView",    m.PasswordReport,   4, null),
                    ("DataQualityView",       m.DataQuality,      4, null),
                    ("DcInventoryView",       m.DcInventory,      4, null),
                };
                var ou = d.Ous[3];
                foreach (var (w, h) in Sizes)
                    foreach (var (viewName, vm, kpiCount, setup) in pages)
                    {
                        Show(app, shell, new Scene(viewName, vm, viewName == "OuBrowserView" ? () =>
                        {
                            m.OuBrowser.Table.SelectedItem = ou;
                            m.OuBrowser.SelectedOuUserCount = ou.UserCount;
                        } : setup), w, h);
                        var view = Find<FrameworkElement>(shell, e => e.GetType().Name == viewName).SingleOrDefault();
                        if (view is null) { problems.Add($"{viewName} {w}x{h}: not shown"); continue; }

                        var header = Find<PageHeader>(view, _ => true).SingleOrDefault();
                        if (header is null) problems.Add($"{viewName} {w}x{h}: no PageHeader");
                        else
                        {
                            CheckVisible(shell, (FrameworkElement)header.Template.FindName("PART_Title", header), view, $"{viewName} title {w}x{h}", problems);
                            CheckOneLine(header, $"{viewName} title {w}x{h}", problems);
                        }

                        var export = Find<SplitButton>(view, _ => true).ToList();
                        if (export.Count != 1) problems.Add($"{viewName} {w}x{h}: {export.Count} export split buttons, expected 1");
                        foreach (var e in export)
                            foreach (var part in new[] { "PART_Primary", "PART_DropDown" })
                                CheckVisible(shell, (FrameworkElement)e.Template.FindName(part, e), view, $"{viewName} export {part} {w}x{h}", problems);
                        // one export per view (M2): no table keeps its own "Export ▾"
                        // tables of the embedded detail views (UserDetail = R6) are not list tables
                        foreach (var t in Find<DataTable>(view, t => t.IsVisible && !InsideDetail(t, view)))
                            if (t.ShowExport) problems.Add($"{viewName} {w}x{h}: a table still shows its own export button");

                        var kpis = Find<KpiTile>(view, _ => true).ToList();
                        if (kpis.Count != kpiCount) problems.Add($"{viewName} KPI tiles {w}x{h}: {kpis.Count}, expected {kpiCount}");
                        foreach (var k in kpis) CheckVisible(shell, k, view, $"{viewName} KPI '{k.Label}' {w}x{h}", problems);
                    }

                // R5 follow-up: with a row selected, the list + detail fit the window — the detail
                // panel lies completely inside the view (it was cut ~80 px at 1100×700 for users)
                foreach (var (w, h) in Sizes)
                {
                    Show(app, shell, new Scene("user-detail", m.UserBrowser, () => m.UserBrowser.Table.SelectedItem = d.Featured), w, h);
                    var users = Find<FrameworkElement>(shell, e => e.GetType().Name == "UserBrowserView").Single();
                    CheckVisible(shell, (FrameworkElement)users.FindName("DetailPanel"), shell, $"user detail panel {w}x{h}", problems);
                    var userHeader = Find<PageHeader>(users, _ => true).Single();
                    CheckVisible(shell, (FrameworkElement)userHeader.Template.FindName("PART_Title", userHeader), users, $"users title with detail {w}x{h}", problems);
                    CheckOneLine(userHeader, $"users title with detail {w}x{h}", problems);

                    Show(app, shell, new Scene("computer-detail", m.ComputerBrowser, () => m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer), w, h);
                    var comps = Find<FrameworkElement>(shell, e => e.GetType().Name == "ComputerBrowserView").Single();
                    CheckVisible(shell, (FrameworkElement)comps.FindName("DetailPanel"), shell, $"computer detail panel {w}x{h}", problems);
                    var compHeader = Find<PageHeader>(comps, _ => true).Single();
                    CheckOneLine(compHeader, $"computers title with detail {w}x{h}", problems);
                }

                // H4: the three time-range options of the timeline are visible
                foreach (var (w, h) in Sizes)
                {
                    Show(app, shell, new Scene("timeline", m.Timeline), w, h);
                    var view = Find<FrameworkElement>(shell, e => e.GetType().Name == "TimelineView").Single();
                    var radios = Find<RadioButton>(view, _ => true).ToList();
                    if (radios.Count != 3) problems.Add($"timeline {w}x{h}: {radios.Count} time-range options, expected 3");
                    foreach (var r in radios) CheckVisible(shell, r, view, $"timeline option '{r.Content}' {w}x{h}", problems);

                    // M8: the OU tree shows its top level
                    Show(app, shell, new Scene("ous", m.OuBrowser), w, h);
                    var ous = Find<FrameworkElement>(shell, e => e.GetType().Name == "OuBrowserView").Single();
                    var first = Find<TreeViewItem>(ous, _ => true).FirstOrDefault();
                    // the header only — an expanded item's bounds include its children
                    var firstHeader = first?.Template.FindName("PART_Header", first) as FrameworkElement;
                    if (firstHeader is null) problems.Add($"OU tree {w}x{h}: no node rendered");
                    else CheckVisible(shell, firstHeader, ous, $"OU tree first node {w}x{h}", problems);
                }
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>A page title that wraps ("Comput|ers") is visible but broken — one line only.</summary>
    private static void CheckOneLine(PageHeader header, string what, List<string> problems)
    {
        if (header.Template.FindName("PART_Title", header) is TextBlock title
            && title.ActualHeight > title.FontSize * title.FontFamily.LineSpacing * 1.5)
            problems.Add($"{what}: wraps onto more than one line ({title.ActualHeight:0} px high)");
    }

    private static bool InsideDetail(DependencyObject element, DependencyObject view)
    {
        for (var e = VisualTreeHelper.GetParent(element); e is not null && e != view; e = VisualTreeHelper.GetParent(e))
            if (e.GetType().Name.EndsWith("DetailView", StringComparison.Ordinal)) return true;
        return false;
    }
}
