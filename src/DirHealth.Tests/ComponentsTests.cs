using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.ViewModels.Tables;
using DirHealth.Desktop.Views.DcInventory;
using DirHealth.Desktop.Views.Shared;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Story R1b (design review 2026-12-06 §3.4): behaviour and token use of the shared composite
/// components in Resources/Components and of the pilot view DcInventory.
/// What it does NOT check: the look (00-gallery-components-*.png, human review), real mouse/keyboard
/// routing through a shown window (keys are fed to the components' key handlers), the opened menu
/// as a popup on screen, screen-reader output (only the accessible names are read).
/// </summary>
[Collection(WpfUiCollection.Name)]
public class ComponentsTests
{
    // ── StatusChip ───────────────────────────────────────────────────────────

    // Every kind is readable: text on chip background ≥ 4.5:1 (WCAG AA for 12 px text)
    [Fact]
    public void StatusChip_EveryKind_TextContrastAtLeast4_5()
    {
        var problems = new List<string>();
        var checkedKinds = 0;
        Run(() =>
        {
            foreach (var kind in Enum.GetValues<Tone>())
            {
                var chip = Laid(new StatusChip { Text = kind.ToString(), Kind = kind });
                var fg = Rgb(((TextBlock)Part(chip, "PART_Text")).Foreground);
                var bg = Rgb(((Border)Part(chip, "PART_Root")).Background);
                var ratio = UiPolishTests.Contrast(fg, bg);
                checkedKinds++;
                if (ratio < 4.5) problems.Add($"{kind}: {ratio:0.00}:1");
                if (AutomationProperties.GetName(chip) != kind.ToString()) problems.Add($"{kind}: accessible name missing");
            }
        });
        Assert.Equal(10, checkedKinds);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // Severity chips use the SeverityPalette badge pair; Failed is the violet state token, not red
    [Fact]
    public void StatusChip_Severity_FromPalette_Failed_NotCritical()
    {
        Run(() =>
        {
            var critical = Laid(new StatusChip { Text = "Critical", Kind = Tone.Critical });
            var failed   = Laid(new StatusChip { Text = "Check failed", Kind = Tone.Failed });
            Assert.Equal(Brush("CriticalBadgeBackgroundBrush"), Rgb(((Border)Part(critical, "PART_Root")).Background));
            Assert.Equal(Brush("StateFailedBackgroundBrush"),   Rgb(((Border)Part(failed, "PART_Root")).Background));
            Assert.NotEqual(Rgb(((Border)Part(critical, "PART_Root")).Background), Rgb(((Border)Part(failed, "PART_Root")).Background));
        });
    }

    // ── KpiTile ──────────────────────────────────────────────────────────────

    [Fact]
    public void KpiTile_Accent_SetsStripe_NeutralHasNone()
    {
        Run(() =>
        {
            var neutral = Laid(new KpiTile { Label = "Domain controllers", Value = "5" });
            Assert.Equal(Visibility.Collapsed, Part(neutral, "PART_Stripe").Visibility);

            var high = Laid(new KpiTile { Label = "End-of-life OS", Value = "2", Accent = Tone.High });
            Assert.Equal(Visibility.Visible, Part(high, "PART_Stripe").Visibility);
            Assert.Equal(Brush("HighSeverityBrush"), Rgb(((Border)Part(high, "PART_Stripe")).Background));
            Assert.Equal("END-OF-LIFE OS", ((TextBlock)Part(high, "PART_Label")).Text);   // overline in capitals …
            Assert.Equal("End-of-life OS: 2", AutomationProperties.GetName(high));        // … spoken in normal case
        });
    }

    // A figure that could not be determined shows "—" in state.failed — not 0, not the Critical red
    [Fact]
    public void KpiTile_Unavailable_ShowsDash_InStateFailed_NotCritical()
    {
        Run(() =>
        {
            var tile = Laid(new KpiTile { Label = "Global catalogs", Value = "0", Caption = "", Accent = Tone.Critical, IsUnavailable = true });
            var value = (TextBlock)Part(tile, "PART_Value");
            Assert.Equal("—", value.Text);
            Assert.Equal(Brush("StateFailedBrush"), Rgb(value.Foreground));
            Assert.Equal(Brush("StateFailedBrush"), Rgb(((Border)Part(tile, "PART_Stripe")).Background));
            Assert.NotEqual(Brush("CriticalSeverityBrush"), Rgb(((Border)Part(tile, "PART_Stripe")).Background));
            Assert.Equal("Not available", ((TextBlock)Part(tile, "PART_Caption")).Text);
            Assert.Equal("Global catalogs: Not available", AutomationProperties.GetName(tile));

            tile.IsUnavailable = false;   // back to the figure once the data is there
            Assert.Equal("0", value.Text);
            Assert.Equal(Brush("TextPrimaryBrush"), Rgb(value.Foreground));
        });
    }

    // ── Banner ───────────────────────────────────────────────────────────────

    // Own banner tokens (not the severity badge tints), a symbol per kind, title readable ≥ 4.5:1
    [Fact]
    public void Banner_EveryKind_OwnTokens_Symbol_ReadableTitle()
    {
        var problems = new List<string>();
        Run(() =>
        {
            var severityTints = new[] { "CriticalBadgeBackgroundBrush", "HighBadgeBackgroundBrush", "MediumBadgeBackgroundBrush", "LowBadgeBackgroundBrush" }
                .Select(Brush).ToHashSet();
            var seen = new HashSet<(byte, byte, byte)>();
            foreach (var kind in Enum.GetValues<BannerKind>())
            {
                var banner = Laid(new Banner { Kind = kind, Title = "LDAP server not reachable", Detail = "Results are from the cached scan." });
                var bg = Rgb(((Border)Part(banner, "PART_Root")).Background);
                if (severityTints.Contains(bg)) problems.Add($"{kind}: uses a severity tint");
                if (!seen.Add(bg)) problems.Add($"{kind}: same background as another kind");
                if (string.IsNullOrWhiteSpace(((TextBlock)Part(banner, "PART_Icon")).Text)) problems.Add($"{kind}: no symbol");
                var ratio = UiPolishTests.Contrast(Brush("TextPrimaryBrush"), bg);
                if (ratio < 4.5) problems.Add($"{kind}: title {ratio:0.00}:1");
                if (!AutomationProperties.GetName(banner).Contains("LDAP server not reachable")) problems.Add($"{kind}: accessible name");
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Banner_ActionButton_OnlyWithActionContent()
    {
        Run(() =>
        {
            var plain = Laid(new Banner { Kind = BannerKind.Warn, Title = "Cached results" });
            Assert.Equal(Visibility.Collapsed, Part(plain, "Action").Visibility);
            var ran = false;
            var withAction = Laid(new Banner { Kind = BannerKind.Failed, Title = "1 check could not run", ActionContent = "View", ActionCommand = new RelayCommand(() => ran = true) });
            var action = (Button)Part(withAction, "Action");
            Assert.Equal(Visibility.Visible, action.Visibility);
            action.Command.Execute(null);
            Assert.True(ran);
        });
    }

    // ── SearchBox ────────────────────────────────────────────────────────────

    [Fact]
    public void SearchBox_Esc_ClearsText_PassesOnWhenEmpty_ClearButtonClears()
    {
        Run(() =>
        {
            var box = Laid(new SearchBox { Placeholder = "Filter by name" });
            Assert.Equal("Filter by name", AutomationProperties.GetName(box));
            Assert.Equal(Visibility.Visible,   Part(box, "Placeholder").Visibility);
            Assert.Equal(Visibility.Collapsed, Part(box, "PART_Clear").Visibility);

            box.Text = "dc01";
            Lay(box);
            Assert.Equal(Visibility.Collapsed, Part(box, "Placeholder").Visibility);
            Assert.Equal(Visibility.Visible,   Part(box, "PART_Clear").Visibility);

            Assert.False(box.HandleKey(Key.Enter));
            Assert.True(box.HandleKey(Key.Escape));
            Assert.Equal("", box.Text);
            Assert.False(box.HandleKey(Key.Escape));   // empty: Esc goes on (e.g. closes a dialog)

            box.Text = "dc02";
            Lay(box);
            ((Button)Part(box, "PART_Clear")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal("", box.Text);
        });
    }

    // ── SplitButton ──────────────────────────────────────────────────────────

    [Fact]
    public void SplitButton_OpenKeys_AltDownAndF4()
    {
        Assert.True(SplitButton.IsOpenKey(Key.System, Key.Down));   // Alt+Down
        Assert.True(SplitButton.IsOpenKey(Key.F4, Key.None));
        Assert.False(SplitButton.IsOpenKey(Key.Down, Key.None));    // plain arrow stays with the focused part
        Assert.False(SplitButton.IsOpenKey(Key.Enter, Key.None));   // Enter = primary action
    }

    // A disabled primary action (no filtered rows) leaves the menu reachable; the arrow opens the
    // menu with the dark style.
    [Fact]
    public void SplitButton_PrimaryDisabled_ArrowStillOpensDarkMenu()
    {
        Run(() =>
        {
            var menu  = new ContextMenu { Items = { new MenuItem { Header = "CSV (all 5)" } } };
            var split = Laid(new SplitButton { Content = "Export CSV", Command = new RelayCommand(() => { }, () => false), ContextMenu = menu });
            Assert.False(Part(split, "PART_Primary").IsEnabled);
            Assert.True(Part(split, "PART_DropDown").IsEnabled);
            Assert.Equal("Export CSV", AutomationProperties.GetName(Part(split, "PART_Primary")));
            Assert.Equal("More options", AutomationProperties.GetName(Part(split, "PART_DropDown")));

            Assert.True(split.OpenDropDown());
            try
            {
                Assert.Same(Application.Current.FindResource("DarkContextMenu"), menu.Style);
                Assert.Same(split, menu.PlacementTarget);
            }
            finally { menu.IsOpen = false; }

            Assert.False(Laid(new SplitButton { Content = "No menu" }).OpenDropDown());
        });
    }

    // ── DataTable / pilot view ───────────────────────────────────────────────

    [Fact]
    public void DataTable_ShowExportFalse_HidesItsOwnExportButton()
    {
        Run(() =>
        {
            var table = new DataTable();
            Assert.Equal(Visibility.Visible, ((Button)table.FindName("ExportButton")).Visibility);   // default: every other view unchanged
            table.ShowExport = false;
            Assert.Equal(Visibility.Collapsed, ((Button)table.FindName("ExportButton")).Visibility);
        });
    }

    // Pilot view: the header's split button carries the same export commands the table menu had,
    // the table's own export button is hidden, the KPIs read the loaded rows, the SearchBox filters.
    [Fact]
    public void DcInventoryView_HeaderExport_UsesTableCommands_KpisAndFilterWork()
    {
        Run(() =>
        {
            var vm = new DcInventoryViewModel(null!) { DomainControllers = Dcs(), HasLoaded = true };
            var view = Laid(new DcInventoryView { DataContext = vm }, 1100, 700);

            var split = Find<SplitButton>(view).Single();
            Assert.Same(vm.Table.ExportFilteredCommand, split.Command);
            // the menu resolves its bindings once opened (it lives outside the visual tree)
            Assert.True(split.OpenDropDown());
            try
            {
                Pump();   // bindings of elements outside the tree attach on the dispatcher
                var items = split.ContextMenu!.Items.OfType<MenuItem>().ToList();
                var commands = items.Select(i => i.Command).Where(c => c is not null).ToList();
                Assert.Contains(vm.Table.ExportAllCommand, commands);
                Assert.Contains(vm.Table.ExportXlsxFilteredCommand, commands);
                Assert.Contains(vm.Table.ExportXlsxAllCommand, commands);
                Assert.Contains(items, i => (i.Header as string) == "CSV (all 3)");
            }
            finally { split.ContextMenu!.IsOpen = false; }
            Assert.Equal(Visibility.Collapsed, ((Button)Find<DataTable>(view).Single().FindName("ExportButton")).Visibility);

            var tiles = Find<KpiTile>(view).ToList();
            Assert.Equal(new[] { "Domain controllers: 3, in this domain", "Global catalogs: 2, of 3 DCs",
                          "FSMO role holders: 2, 5 roles held", "End-of-life OS: 1, no more security updates" },
                         tiles.Select(t => AutomationProperties.GetName(t)).ToArray());
            Assert.Equal(Tone.High, tiles[3].Accent);

            var search = Find<SearchBox>(view).Single();
            search.Text = "pdc";
            Assert.Equal("pdc", vm.FilterText);
            Assert.Equal(new[] { "DC01" }, vm.Table.FilteredRows.Select(d => d.Name).ToArray());
            Assert.Equal("1 of 3", vm.Table.CountLabel);
            search.HandleKey(Key.Escape);
            Assert.Equal(3, vm.Table.FilteredCount);

            vm.HasError = true;   // failed load: KPIs say "not available", not 0
            Assert.All(Find<KpiTile>(view), t => Assert.Equal("—", ((TextBlock)Part(t, "PART_Value")).Text));
        });
    }

    [Fact]
    public void DcInventoryViewModel_Filter_MatchesNameOsFsmoAndDn_CaseInsensitive()
    {
        var dcs = Dcs();
        string[] Hit(string text)
        {
            var match = DcInventoryViewModel.Matches(text);
            return dcs.Where(d => match is null || match(d)).Select(d => d.Name).ToArray();
        }
        Assert.Null(DcInventoryViewModel.Matches("  "));
        Assert.Equal(new[] { "DC01", "DC02", "DC03" }, Hit(""));
        Assert.Equal(new[] { "DC01" }, Hit("2012 r2"));
        Assert.Equal(new[] { "DC02" }, Hit("schema"));
        Assert.Equal(new[] { "DC03" }, Hit("ou=branch"));
        Assert.Equal(new[] { "DC02" }, Hit("dc02"));

        var vm = new DcInventoryViewModel(null!) { DomainControllers = dcs };
        Assert.Equal(2, vm.FsmoHolderCount);
        Assert.Equal(5, vm.FsmoRoleCount);
        vm.FilterText = "schema";
        Assert.Equal("text='schema'", vm.Table.FilterDescription!());
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    internal static List<AdDomainController> Dcs() =>
    [
        new() { Name = "DC01", OperatingSystem = "Windows Server 2012 R2 Standard", IsGlobalCatalog = true, IsEol = true,
                FsmoRoles = ["PDC", "RID", "Infrastructure"], DistinguishedName = "CN=DC01,OU=Domain Controllers,DC=contoso,DC=local" },
        new() { Name = "DC02", OperatingSystem = "Windows Server 2022 Standard", IsGlobalCatalog = true,
                FsmoRoles = ["Schema", "Domain Naming"], DistinguishedName = "CN=DC02,OU=Domain Controllers,DC=contoso,DC=local" },
        new() { Name = "DC03", OperatingSystem = "Windows Server 2019 Standard",
                DistinguishedName = "CN=DC03,OU=Branch,OU=Domain Controllers,DC=contoso,DC=local" },
    ];

    private static void Run(Action a) => ViewSmokeTests.OnSta(() => { ViewSmokeTests.EnsureResources(); a(); });

    private static T Laid<T>(T e, int w = 600, int h = 200) where T : FrameworkElement
    {
        var host = new Border { Child = e, Width = w, Height = h };
        host.Measure(new Size(w, h));
        host.Arrange(new Rect(0, 0, w, h));
        host.UpdateLayout();
        return e;
    }

    private static void Pump()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static void Lay(FrameworkElement e) => ((FrameworkElement)e.Parent).UpdateLayout();

    private static FrameworkElement Part(Control c, string name)
    {
        c.ApplyTemplate();
        return c.Template.FindName(name, c) as FrameworkElement ?? throw new InvalidOperationException($"{c.GetType().Name}: no part {name}");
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

    private static (byte R, byte G, byte B) Brush(string key) => Rgb((System.Windows.Media.Brush)Application.Current.FindResource(key));

    private static (byte R, byte G, byte B) Rgb(System.Windows.Media.Brush? b) =>
        b is SolidColorBrush s ? (s.Color.R, s.Color.G, s.Color.B) : throw new InvalidOperationException($"not a solid brush: {b}");
}

/// <summary>R1b pilot: the export behind the header's split button still writes the filtered rows
/// plus the .meta.txt side-car with the filter (replaces TableViewModel.PickSavePathFor).</summary>
[Collection(ExportHookCollection.Name)]
public sealed class DcInventoryExportTests : IDisposable
{
    private readonly Func<string, ExportFormat, string?> _saved = TableViewModel.PickSavePathFor;
    private readonly string _dir = Directory.CreateTempSubdirectory("dh-r1b-export-").FullName;

    public void Dispose()
    {
        TableViewModel.PickSavePathFor = _saved;
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
    }

    [Fact]
    public void FilteredExport_WritesFilteredRows_AndMetaWithFilter()
    {
        var vm  = new DcInventoryViewModel(null!) { DomainControllers = ComponentsTests.Dcs(), FilterText = "schema" };
        var csv = Path.Combine(_dir, "dcs.csv");
        TableViewModel.PickSavePathFor = (_, _) => csv;

        vm.Table.ExportFilteredCommand.Execute(null);

        var lines = File.ReadAllLines(csv);
        Assert.Equal(2, lines.Length);                          // header + DC02
        Assert.Contains("DC02", lines[1]);
        Assert.Contains("text='schema'", File.ReadAllText(Path.Combine(_dir, "dcs.meta.txt")));
    }
}
