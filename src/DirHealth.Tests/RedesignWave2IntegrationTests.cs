using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.ViewModels.Tables;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Redesign wave 2 integration (R5 lists + R6 details + R7 login/settings, design review 2026-12-06):
/// - one input style: DarkTextBox/DarkPasswordBox apply their Padding once (R7's FormTextBox merged in),
///   the SearchBox has the same height;
/// - the login error names the account once ("CONTOSO\j.wagner", not "contoso.local\CONTOSO\j.wagner").
/// The GPO export check is in <see cref="RedesignWave2ExportTests"/> (export hooks collection), the
/// Users/Computers split layout guard in UiPreviewTests (partial below).
/// What it does NOT check: hover/focus colours of the inputs (gallery PNGs), dragging the splitter
/// (GridSplitter is WPF's own; only its wiring and the column limits are checked).
/// </summary>
[Collection(WpfUiCollection.Name)]
public class RedesignWave2IntegrationTests
{
    // ── one input style ─────────────────────────────────────────────────────

    [Fact]
    public void Inputs_OneStyle_PaddingOnce_HeightFromTokens()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            Assert.Null(Application.Current.TryFindResource("FormTextBox"));       // merged, no second variant
            Assert.Null(Application.Current.TryFindResource("FormPasswordBox"));

            var height = (double)Application.Current.FindResource("ControlHeight");
            var text   = new TextBox { Style = (Style)Application.Current.FindResource("DarkTextBox"), Text = "contoso.local", Width = 300 };
            var empty  = new TextBox { Style = (Style)Application.Current.FindResource("DarkTextBox"), Tag = "Reason (required)", Width = 300 };
            var pwd    = new PasswordBox { Style = (Style)Application.Current.FindResource("DarkPasswordBox"), Password = "x", Width = 300 };
            var search = new SearchBox { Placeholder = "Search users", Width = 300 };
            RedesignR7Tests.Laid(new StackPanel { Children = { text, empty, pwd, search } }, 400, 300);

            Assert.Equal(height, text.ActualHeight, 0.5);
            Assert.Equal(height, pwd.ActualHeight, 0.5);
            Assert.Equal(height, search.ActualHeight, 0.5);              // SearchBox: same height, no double padding
            Assert.InRange(RedesignR7Tests.TextIndent(text), 9, 14);
            Assert.InRange(RedesignR7Tests.TextIndent(pwd), 9, 14);
            // the placeholder starts where the text starts (±1 px)
            var watermark = (TextBlock)empty.Template.FindName("Watermark", empty);
            Assert.Equal(Visibility.Visible, watermark.Visibility);
            var markLeft = watermark.TransformToAncestor(empty).Transform(new Point(0, 0)).X + watermark.Padding.Left;
            Assert.InRange(markLeft, RedesignR7Tests.TextIndent(empty) - 1, RedesignR7Tests.TextIndent(empty) + 1);
        });
    }

    // Tag="error" is the login's error state — never shown as placeholder text
    [Fact]
    public void Inputs_TagError_IsAState_NotAPlaceholder()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var box = new TextBox { Style = (Style)Application.Current.FindResource("DarkTextBox"), Tag = "error", Width = 300 };
            var pwd = new PasswordBox { Style = (Style)Application.Current.FindResource("DarkPasswordBox"), Tag = "error", Width = 300 };
            RedesignR7Tests.Laid(new StackPanel { Children = { box, pwd } }, 400, 200);

            Assert.Equal(Visibility.Collapsed, ((TextBlock)box.Template.FindName("Watermark", box)).Visibility);
            var error = ((SolidColorBrush)Application.Current.FindResource("InputErrorBrush")).Color;
            Assert.Equal(error, ((SolidColorBrush)((Border)box.Template.FindName("Bd", box)).BorderBrush).Color);
            Assert.Equal(error, ((SolidColorBrush)((Border)pwd.Template.FindName("Bd", pwd)).BorderBrush).Color);
        });
    }

    // no view uses a removed key or sets its own input padding next to the shared style
    [Fact]
    public void Views_UseTheSharedInputStyles()
    {
        var app   = ReadOnlyGuardTests.FindDesktopSourceDir();
        var files = Directory.GetFiles(Path.Combine(app, "Views"), "*.xaml", SearchOption.AllDirectories);
        Assert.True(files.Length >= 20, $"{files.Length} view files");
        var hits = files.SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, i, l)))
            .Where(x => Regex.IsMatch(x.l, @"\bForm(TextBox|PasswordBox)\b"))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        Assert.True(hits.Count == 0, string.Join(", ", hits));
        var login = File.ReadAllText(Path.Combine(app, "Views", "Login", "LoginWindow.xaml"));
        Assert.Contains("BasedOn=\"{StaticResource DarkTextBox}\"", login);
        Assert.Contains("BasedOn=\"{StaticResource DarkPasswordBox}\"", login);
    }

    // 900×600 preview: a narrow KPI tile broke "findings" inside the word — captions wrap between words
    [Fact]
    public void KpiTile_Caption_WrapsBetweenWordsOnly()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tile = new KpiTile { Label = "Critical", Value = "1", Caption = "open findings" };
            RedesignR7Tests.Laid(new Border { Child = tile }, 70, 120);   // hosted like on a page
            tile.ApplyTemplate();
            var caption = (TextBlock)tile.Template.FindName("PART_Caption", tile);
            Assert.Equal(TextWrapping.WrapWithOverflow, caption.TextWrapping);
            Assert.Equal(TextTrimming.CharacterEllipsis, caption.TextTrimming);
        });
    }

    // ── login message ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("contoso.local", "j.wagner",               @"contoso.local\j.wagner")]
    [InlineData("contoso.local", @"CONTOSO\j.wagner",      @"CONTOSO\j.wagner")]
    [InlineData("contoso.local", "j.wagner@contoso.local", "j.wagner@contoso.local")]
    [InlineData("",              "j.wagner",               "j.wagner")]
    [InlineData(null,            " j.wagner ",             "j.wagner")]
    public void LoginError_NamesTheAccountOnce(string? domain, string user, string expected) =>
        Assert.Equal(expected, LoginViewModel.AccountLabel(domain, user));

    // the message is built with AccountLabel (display only — the bind uses the fields unchanged)
    [Fact]
    public void LoginError_MessageUsesAccountLabel()
    {
        var src = File.ReadAllText(Path.Combine(ReadOnlyGuardTests.FindDesktopSourceDir(), "ViewModels", "LoginViewModel.cs"));
        Assert.Contains("{AccountLabel(Domain, Username)} is not a member of", src);
        Assert.DoesNotContain(@"{Domain}\\{Username}", src);
        Assert.Contains("_connector.Username = Username;", src);    // credentials untouched
    }
}

/// <summary>Wave 2: "Visible columns only" keeps export-only columns (GPO GUID).</summary>
[Collection(ExportHookCollection.Name)]
public sealed class RedesignWave2ExportTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("dh-w2-");
    private readonly ColumnLayoutStore _savedStore = TableViewModel.LayoutStore;
    public RedesignWave2ExportTests() => TableViewModel.LayoutStore = new ColumnLayoutStore(Path.Combine(_dir.FullName, "columns.json"));
    public void Dispose()
    {
        TableViewModel.LayoutStore = _savedStore;
        _dir.Delete(recursive: true);
    }

    [Fact]
    public void GpoExport_VisibleColumnsOnly_KeepsGuid_DropsHiddenGridColumn()
    {
        var path  = Path.Combine(_dir.FullName, "gpos.csv");
        var saved = TableViewModel.PickSavePath;
        try
        {
            TableViewModel.PickSavePath = _ => path;
            var t = new TableViewModel<AdGpo>("GPOs", ViewColumns.Gpos);
            t.SetRows([new AdGpo { DisplayName = "Default Domain Policy", Guid = "{31B2F340-016D-11D2-945F-00C04FB984F9}", LinkCount = 1 }]);
            Assert.Null(ViewColumns.Gpos.Single(c => c.Header == "GUID").BindingPath);   // still export-only in the grid
            t.SetColumnHidden("Links", true);
            t.SetColumnHidden("GUID", true);                                               // not choosable → ignored
            Assert.Equal(1, t.HiddenCount);

            t.ExportVisibleOnly = true;
            t.ExportAllCommand.Execute(null);
            var lines = File.ReadAllLines(path);
            Assert.Contains("GUID", lines[0]);
            Assert.DoesNotContain("Links", lines[0]);
            Assert.Contains("{31B2F340-016D-11D2-945F-00C04FB984F9}", lines[1]);
            Assert.Contains("columns: visible only", File.ReadAllText(ExportMetadata.MetaPathFor(path)));

            t.ExportVisibleOnly = false;
            t.ExportAllCommand.Execute(null);
            Assert.Contains("Links", File.ReadAllLines(path)[0]);
            Assert.Contains("GUID", File.ReadAllLines(path)[0]);
        }
        finally { TableViewModel.PickSavePath = saved; }
    }

    // the same rule for every export-only column (Timeline DN, search SID/DN, finding objects SID)
    [Fact]
    public void ExportOnlyColumns_StayInVisibleOnlyExport()
    {
        var t = new TableViewModel<AdRecentChange>("Timeline", ViewColumns.RecentChanges) { ExportVisibleOnly = true };
        t.SetColumnHidden("Type", true);
        Assert.Contains(t.ExportColumns, c => c.Header == "Distinguished Name");
        Assert.DoesNotContain(t.ExportColumns, c => c.Header == "Type");
    }
}

public partial class UiPreviewTests
{
    // ── wave 2 layout guard: Users/Computers with the detail open — list ≥ 340, detail ≥ 440, both
    //    inside the window, splitter only while the detail is open ──
    [Fact]
    public void Wave2_BrowserDetail_ListAndDetailFit_AtSupportedSizes()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-w2-layout-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                var pages = new (string View, BaseViewModel Vm, Action Open, Action Close, string[] Key)[]
                {
                    ("UserBrowserView", m.UserBrowser,
                        () => m.UserBrowser.Table.SelectedItem = d.Featured,
                        () => { m.UserBrowser.Table.SelectedItem = null; m.UserBrowser.ShowDetail = false; },
                        ["UserName", "ExportDossierButton"]),
                    ("ComputerBrowserView", m.ComputerBrowser,
                        () => m.ComputerBrowser.Table.SelectedItem = d.FeaturedComputer,
                        () => { m.ComputerBrowser.Table.SelectedItem = null; m.ComputerBrowser.ShowDetail = false; },
                        ["ComputerName", "LoadLiveButton", "WmiNote"]),
                };
                // Polish P1: only where the page is wide enough for list and detail side by side
                // (1280×800); below that the detail lies over the list — PolishResponsiveTests.cs
                foreach (var (w, h) in Sizes.Where(x => !ResponsiveLayout.IsOverlayWidth(x.W - ShellChromeWidth)))
                    foreach (var (viewName, vm, open, close, keys) in pages)
                    {
                        Show(app, shell, new Scene(viewName, vm, open), w, h);
                        var view     = Find<FrameworkElement>(shell, e => e.GetType().Name == viewName).Single();
                        var detail   = (FrameworkElement)view.FindName("DetailPanel");
                        var splitter = Find<GridSplitter>(view, _ => true).Single();
                        var root     = (Grid)VisualTreeHelper.GetParent(detail);
                        var list     = root.Children.OfType<Border>().Single(b => Grid.GetColumn(b) == 0);
                        CheckVisible(shell, detail, shell, $"{viewName} detail panel {w}x{h}", problems);
                        CheckVisible(shell, list, shell, $"{viewName} list {w}x{h}", problems);
                        if (list.ActualWidth < 340 - 0.5) problems.Add($"{viewName} list {w}x{h}: {list.ActualWidth:0} px < 340");
                        if (detail.ActualWidth < 440 - 0.5) problems.Add($"{viewName} detail {w}x{h}: {detail.ActualWidth:0} px < 440");
                        if (splitter.Visibility != Visibility.Visible) problems.Add($"{viewName} splitter {w}x{h}: not shown with the detail open");
                        var detailView = Find<FrameworkElement>(detail, e => e.GetType().Name.EndsWith("DetailView", StringComparison.Ordinal)).First();
                        foreach (var key in keys)
                            if (detailView.FindName(key) is FrameworkElement k)
                                CheckVisible(shell, k, detail, $"{viewName} detail '{key}' {w}x{h}", problems);
                            else problems.Add($"{viewName} detail '{key}': not found");

                        // closed: the detail column collapses to 0, the list takes the width, no splitter
                        Show(app, shell, new Scene(viewName, vm, close), w, h);
                        view = Find<FrameworkElement>(shell, e => e.GetType().Name == viewName).Single();
                        root = (Grid)VisualTreeHelper.GetParent((FrameworkElement)view.FindName("DetailPanel"));
                        if (root.ColumnDefinitions[2].ActualWidth > 0.5) problems.Add($"{viewName} {w}x{h}: detail column {root.ColumnDefinitions[2].ActualWidth:0} px while closed");
                        if (Find<GridSplitter>(view, _ => true).Single().Visibility == Visibility.Visible) problems.Add($"{viewName} {w}x{h}: splitter visible while closed");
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
}
