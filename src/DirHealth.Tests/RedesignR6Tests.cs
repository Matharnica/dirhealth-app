using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.Views.AdSearch;
using DirHealth.Desktop.Views.ComputerDetail;
using DirHealth.Desktop.Views.UserDetail;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Story R6 (design review 2026-12-06: K3, H8, M3, M11, M13, N6): detail panels and search — user
/// detail with risk flags on top and grouped attributes, computer detail with status chips, ISO dates
/// and level chips in the event log, AD search in two columns with a tip per mode and the LDAP warning
/// kept, dark copy menus. The layout at 1100×700 / 1280×800 is guarded in UiPreviewTests.
/// What it does NOT check: the look (06/08/19/20 previews, human review), real mouse/keyboard input,
/// localized event log level names (Win32_NTLogEvent.Type is matched in English only).
/// </summary>
[Collection(WpfUiCollection.Name)]
public sealed class RedesignR6Tests
{
    private static AdUser User(int uac = 0x200, bool spn = false, bool enabled = true, string delegation = "",
                               bool neverExpires = false, bool adminCount = false) => new()
    {
        SamAccountName = "jdoe", DisplayName = "John Doe", Email = "jdoe@contoso.local",
        DistinguishedName = "CN=John Doe,OU=Staff,DC=contoso,DC=local", Sid = "S-1-5-21-1-2-3-1104",
        UserAccountControl = uac, HasSpn = spn, Spns = spn ? ["HTTP/web01"] : [], IsEnabled = enabled,
        Delegation = delegation, PasswordNeverExpires = neverExpires, AdminCount = adminCount,
        Manager = @"CN=Wolf\, Greta,OU=Staff,DC=contoso,DC=local",
    };

    // ── risk flags (M11) ─────────────────────────────────────────────────────

    [Fact]
    public void RiskFlags_CleanUser_None()
    {
        Assert.Empty(UserRiskFlags.For(User()));
    }

    [Fact]
    public void RiskFlags_EveryRiskyProperty_GetsAChip()
    {
        var u = User(uac: 0x200 | 0x20 | 0x400000, spn: true, delegation: "Unconstrained", neverExpires: true, adminCount: true);
        var texts = UserRiskFlags.For(u).Select(f => f.Text).ToList();
        Assert.Equal(["Kerberoastable (SPN)", "AS-REP roastable", "Unconstrained delegation",
                      "Password not required", "Password never expires", "adminCount = 1"], texts);
        Assert.All(UserRiskFlags.For(u), f => Assert.False(string.IsNullOrWhiteSpace(f.Explanation)));
    }

    [Fact]
    public void RiskFlags_SpnOnDisabledAccount_IsNeutralNotKerberoastable()
    {
        var flag = Assert.Single(UserRiskFlags.For(User(spn: true, enabled: false)));
        Assert.Equal(Tone.Neutral, flag.Kind);
        Assert.DoesNotContain("Kerberoastable", flag.Text);
    }

    [Theory]
    [InlineData("Constrained (any protocol)", Tone.Warn)]
    [InlineData("Constrained", Tone.Info)]
    public void RiskFlags_ConstrainedDelegation(string delegation, Tone tone)
    {
        var flag = Assert.Single(UserRiskFlags.For(User(delegation: delegation)));
        Assert.Equal(tone, flag.Kind);
    }

    // ── grouped attributes (M11) ─────────────────────────────────────────────

    [Fact]
    public void Groups_EveryDetailRow_AppearsExactlyOnce_InAKnownGroup()
    {
        var rows   = UserDetailRows.Build(User(spn: true), DateTime.UtcNow);
        var groups = DetailGroups.Build(rows);
        var labels = groups.SelectMany(g => g.Items).Select(i => i.Label).ToList();
        Assert.Equal(rows.Select(r => r.Label).OrderBy(l => l), labels.OrderBy(l => l));
        // the mapping knows every label UserDetailRows produces today — nothing falls into OTHER
        Assert.DoesNotContain(groups, g => g.Title == "OTHER");
        Assert.Equal(["IDENTITY", "LOGON & PASSWORD", "KERBEROS & PRIVILEGES", "ORGANISATION"], groups.Select(g => g.Title));
    }

    [Fact]
    public void Groups_UnknownLabel_GoesToOther_NotLost()
    {
        var groups = DetailGroups.Build([new DetailRow("Display Name", "x"), new DetailRow("Brand new", "y")]);
        Assert.Equal("Brand new", Assert.Single(groups.Single(g => g.Title == "OTHER").Items).Label);
    }

    [Fact]
    public void Groups_WarnFlag_And_MonoIdentifiers_AreKept()
    {
        var items = DetailGroups.Build(UserDetailRows.Build(User(spn: true), null)).SelectMany(g => g.Items).ToList();
        Assert.True(items.Single(i => i.Label == "Kerberoastable").Warn);
        Assert.True(items.Single(i => i.Label == "SID").Mono);
        Assert.True(items.Single(i => i.Label == "Distinguished Name").Mono);
        Assert.False(items.Single(i => i.Label == "Display Name").Mono);
    }

    [Fact]
    public void Groups_Manager_ShowsNameWithDnBelow()
    {
        var manager = DetailGroups.Build(UserDetailRows.Build(User(), null)).SelectMany(g => g.Items).Single(i => i.Label == "Manager");
        Assert.Equal("Wolf, Greta", manager.Value);
        Assert.Equal(@"CN=Wolf\, Greta,OU=Staff,DC=contoso,DC=local", manager.Secondary);
    }

    [Theory]
    [InlineData("CN=Greta Wolf,OU=Users,DC=contoso,DC=local", "Greta Wolf")]
    [InlineData(@"CN=Wolf\, Greta,OU=Users,DC=contoso,DC=local", "Wolf, Greta")]
    [InlineData("OU=Users,DC=contoso,DC=local", "OU=Users,DC=contoso,DC=local")]
    [InlineData("—", "—")]
    public void CommonName_FromDn(string dn, string expected) => Assert.Equal(expected, DetailGroups.CommonName(dn));

    [Fact]
    public async Task UserDetailVm_Load_FillsFlagsGroupsHeader_DossierListUnchanged()
    {
        var vm = new UserDetailViewModel(null);
        var u  = User(uac: 0x200 | 0x2, spn: true, enabled: false);
        await vm.LoadAsync(u);
        Assert.Equal("jdoe  ·  jdoe@contoso.local", vm.Subtitle);
        Assert.True(vm.IsDisabled);
        Assert.True(vm.HasRiskFlags);
        Assert.False(vm.HasNoRiskFlags);
        Assert.Equal(vm.Attributes.Count, vm.AttributeGroups.Sum(g => g.Items.Count));
        // the dossier still gets the flat list in the original order
        Assert.Equal(UserDetailRows.Build(u, null).Select(r => r.Label), vm.Attributes.Select(r => r.Label));

        await vm.LoadAsync(User());
        Assert.False(vm.IsDisabled);
        Assert.True(vm.HasNoRiskFlags);
    }

    // ── computer detail (M3, M13) ────────────────────────────────────────────

    private sealed class FakeWmi : IWmiClient
    {
        public long Ping { get; set; } = 4;
        public Task<long> PingTimeMs(string fqdn) => Task.FromResult(Ping);
        public Task<List<WmiDisk>> GetDisksAsync(string fqdn) => Task.FromResult(new List<WmiDisk> { new() { Drive = "C:", TotalBytes = 100, FreeBytes = 40 } });
        public Task<List<WmiLocalAdmin>> GetLocalAdminsAsync(string fqdn) => Task.FromResult(new List<WmiLocalAdmin>());
        public Task<List<WmiLoggedOnUser>> GetLoggedOnUsersAsync(string fqdn) => Task.FromResult(new List<WmiLoggedOnUser>());
        public Task<List<WmiEventLogEntry>> GetEventLogAsync(string fqdn, string logName, string? severityFilter, int maxEntries) =>
            Task.FromResult(new List<WmiEventLogEntry>
            {
                new() { TimeGenerated = new DateTime(2026, 12, 6, 18, 8, 11), Level = "Error",       Source = "disk", Message = "Bad block" },
                new() { TimeGenerated = new DateTime(2026, 12, 6, 17, 0, 0),  Level = "Warning",     Source = "Time", Message = "No DC" },
                new() { TimeGenerated = new DateTime(2026, 12, 6, 16, 0, 0),  Level = "Information", Source = "GP",   Message = "OK" },
            });
    }

    private static AdComputer Pc(bool enabled = true) => new()
    {
        Name = "WS01", DnsHostName = "ws01.contoso.local", IsEnabled = enabled, OperatingSystem = "Windows 11 Pro",
        DistinguishedName = "CN=WS01,OU=Clients,DC=contoso,DC=local", LastLogon = new DateTime(2026, 12, 4, 9, 30, 0),
    };

    [Fact]
    public async Task ComputerVm_OnlineChips_OnlyAfterLiveDetails()
    {
        var wmi = new FakeWmi();
        var vm  = new ComputerDetailViewModel(wmi);
        await vm.LoadAsync(Pc(enabled: false));
        Assert.True(vm.IsDisabled);
        Assert.False(vm.ShowOnline);
        Assert.False(vm.ShowOffline);              // unknown before the click — no verdict

        await vm.LoadLiveDetailsAsync();
        Assert.True(vm.ShowOnline);
        Assert.False(vm.ShowOffline);

        wmi.Ping = -1;
        await vm.LoadLiveDetailsAsync();
        Assert.False(vm.ShowOnline);
        Assert.True(vm.ShowOffline);
    }

    [Theory]
    [InlineData("Error", Tone.Critical)]
    [InlineData("Audit Failure", Tone.Critical)]
    [InlineData("Warning", Tone.Warn)]
    [InlineData("Information", Tone.Info)]
    [InlineData("Audit Success", Tone.Ok)]
    [InlineData("", Tone.Neutral)]
    [InlineData(null, Tone.Neutral)]
    public void EventLevel_Tone(string? level, Tone tone) => Assert.Equal(tone, EventLevelToneConverter.For(level));

    [Fact]
    public void ComputerView_EventLog_LevelChips_IsoTime_FullWmiNote()
    {
        Run(() =>
        {
            var vm = new ComputerDetailViewModel(new FakeWmi());
            vm.LoadAsync(Pc()).GetAwaiter().GetResult();
            vm.LoadLiveDetailsAsync().GetAwaiter().GetResult();
            var view = Laid(new ComputerDetailView { DataContext = vm }, 460, 700);
            var tabs = Find<TabControl>(view).Single();
            Assert.Equal(["Overview", "Disks", "Local Admins", "Logged On", "Eventlog"], tabs.Items.OfType<TabItem>().Select(t => (string)t.Header));
            tabs.SelectedIndex = 4;
            Laid(view, 460, 700);

            var grid  = (DataGrid)view.FindName("EventLogGrid");
            var chips = Find<StatusChip>(grid).ToList();
            Assert.Equal(["Error", "Warning", "Information"], chips.Select(c => c.Text));
            Assert.Equal([Tone.Critical, Tone.Warn, Tone.Info], chips.Select(c => c.Kind));
            Assert.Contains(Find<TextBlock>(grid), t => t.Text == "2026-12-06 18:08:11");

            // H1: the note is complete, word for word — never shortened
            var note = (TextBlock)view.FindName("WmiNote");
            var text = string.Concat(note.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text));
            Assert.Equal("Connects to ws01.contoso.local (ping + WMI) with your own Windows account over Kerberos — no NTLM fallback.", text);
            Assert.Equal(TextWrapping.Wrap, note.TextWrapping);

            // header chips: Enabled + Online after the live load
            var header = Find<StatusChip>((DependencyObject)view.FindName("StatusChips")).Where(c => Visible(c, view)).Select(c => c.Text).ToList();
            Assert.Equal(["Enabled", "Online"], header);
        });
    }

    [Fact]
    public void ComputerView_Overview_LastLogonIso()
    {
        Run(() =>
        {
            var vm = new ComputerDetailViewModel(new FakeWmi());
            vm.LoadAsync(Pc()).GetAwaiter().GetResult();
            var view = Laid(new ComputerDetailView { DataContext = vm }, 460, 700);
            Assert.Contains(Find<TextBox>(view), t => t.Text == "2026-12-04 09:30");
            Assert.DoesNotContain(Find<TextBox>(view), t => t.Text.Contains("04.12.2026"));
        });
    }

    // ── user detail view ─────────────────────────────────────────────────────

    [Fact]
    public void UserView_HeaderExport_RiskChips_GroupedAttributes_DarkCopyMenu()
    {
        Run(() =>
        {
            var vm = new UserDetailViewModel(null);
            vm.LoadAsync(User(uac: 0x200 | 0x400000, spn: true)).GetAwaiter().GetResult();
            var view = Laid(new UserDetailView { DataContext = vm }, 440, 900);

            var export = (Button)view.FindName("ExportDossierButton");
            Assert.Same(vm.ExportPdfCommand, export.Command);
            Assert.True(export.IsEnabled);

            var flags = Find<StatusChip>((DependencyObject)view.FindName("RiskFlagList")).Select(c => c.Text).ToList();
            Assert.Equal(["Kerberoastable (SPN)", "AS-REP roastable"], flags);

            var headings = Find<TextBlock>((DependencyObject)view.FindName("AttributeGroupList")).Select(t => t.Text).ToList();
            Assert.Contains("IDENTITY", headings);
            Assert.Contains("KERBEROS & PRIVILEGES", headings);

            // the selectable values carry the dark copy menu
            var dark  = Application.Current.FindResource("DarkContextMenu");
            var value = Find<TextBox>((DependencyObject)view.FindName("AttributeGroupList")).First();
            Assert.NotNull(value.ContextMenu);
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.Same(dark, ResolvedStyle(value.ContextMenu!));
        });
    }

    // ── AD search (H8, N6) ───────────────────────────────────────────────────

    [Fact]
    public void SearchVm_ModeHint_PerMode_NoneInLdapMode()
    {
        var vm = new AdSearchViewModel();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Contains("user:", vm.ModeHint);
        foreach (var mode in vm.Modes.Where(m => m.Mode != SearchMode.Ldap))
            Assert.False(string.IsNullOrWhiteSpace(AdSearchViewModel.ModeHintFor(mode.Mode)), mode.Label);
        vm.SelectedMode = vm.Modes.Single(m => m.Mode == SearchMode.Ldap);
        Assert.Equal("", vm.ModeHint);
        Assert.Contains(nameof(AdSearchViewModel.ModeHint), changed);
        Assert.Contains(nameof(AdSearchViewModel.QueryPlaceholder), changed);
        Assert.Contains("LDAP", vm.QueryPlaceholder);
    }

    [Fact]
    public void SearchView_LdapMode_ShowsWarning_HidesPrefixTip()
    {
        Run(() =>
        {
            var vm   = new AdSearchViewModel();
            var view = Laid(new AdSearchView { DataContext = vm }, 890, 700);
            var warn = (Banner)view.FindName("LdapWarning");
            var tip  = (TextBlock)view.FindName("ModeHintText");
            Assert.Equal(Visibility.Collapsed, warn.Visibility);
            Assert.Equal(Visibility.Visible, tip.Visibility);

            vm.SelectedMode = vm.Modes.Single(m => m.Mode == SearchMode.Ldap);
            Laid(view, 890, 700);
            Assert.Equal(Visibility.Visible, warn.Visibility);
            Assert.Equal(BannerKind.Warn, warn.Kind);
            Assert.Contains("Unrestricted Access", warn.Title);
            Assert.Equal(Visibility.Collapsed, tip.Visibility);
        });
    }

    [Fact]
    public void SearchView_TwoColumns_DetailBesideResults()
    {
        Run(() =>
        {
            var vm   = new AdSearchViewModel();
            var view = Laid(new AdSearchView { DataContext = vm }, 842, 650);
            var bar = (FrameworkElement)view.FindName("SearchBar");
            Assert.IsType<SearchBox>(view.FindName("QueryBox"));
            var panel = (FrameworkElement)view.FindName("DetailPanel");
            // search bar spans the page above the results; the detail sits in the second column
            Assert.Equal(4, Grid.GetRow((UIElement)VisualTreeHelper.GetParent(panel)));
            Assert.Equal(1, Grid.GetColumn(panel));
            Assert.Equal(1, Grid.GetRow(bar));
        });
    }

    // ── static: tokens only in the three views ───────────────────────────────

    [Theory]
    [InlineData("UserDetail", "UserDetailView.xaml")]
    [InlineData("ComputerDetail", "ComputerDetailView.xaml")]
    [InlineData("AdSearch", "AdSearchView.xaml")]
    public void Views_NoHexColours_NoTinyFonts(string folder, string file)
    {
        var xaml = File.ReadAllText(Path.Combine(ReadOnlyGuardTests.FindDesktopSourceDir(), "Views", folder, file));
        Assert.DoesNotMatch(@"=""#[0-9A-Fa-f]{6,8}""", xaml);
        foreach (Match m in Regex.Matches(xaml, @"FontSize=""(\d+)"""))
            Assert.True(int.Parse(m.Groups[1].Value) >= 11, $"{file}: FontSize {m.Groups[1].Value}");
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static void Run(Action a) => ViewSmokeTests.OnSta(() => { ViewSmokeTests.EnsureResources(); a(); });

    // A ContextMenu in resources carries its style as a DynamicResource reference
    private static object? ResolvedStyle(ContextMenu menu) => menu.Style;

    private static T Laid<T>(T e, int w, int h) where T : FrameworkElement
    {
        var host = e.Parent as Border ?? new Border { Child = e };
        host.Width = w; host.Height = h;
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
