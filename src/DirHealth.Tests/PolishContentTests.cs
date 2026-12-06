using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using DirHealth.Desktop.Core.Export.Reports;
using DirHealth.Desktop.Core.Services;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.ViewModels.Tables;
using DirHealth.Desktop.Views.Findings;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Polish P2 (design re-review 2026-12-06, top 5 items 2–5: NH2, N1, NM3, H7, NN1, NM1, NM2, NN3, NM4, H3):
/// one version source, short finding titles outside the card, the failed-checks hint once per view,
/// counts without "(s)", chips only for deviations, data quality levels that are not severities, and
/// the finding card with a table as tall as its rows and a folded exception form.
/// What it does NOT check: the look (CI artifact ui-previews, human review), the title bar text itself
/// (RedesignR2Tests' shell guard checks "v" + AppInfo.Version), real mouse input, exact pixel heights of
/// the DataTable on a real desktop (the table height is computed from approximate row metrics).
/// </summary>
[Collection(WpfUiCollection.Name)]
public sealed class PolishContentTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("dh-p2-");
    public void Dispose() => _dir.Delete(recursive: true);
    private string P(string name) => Path.Combine(_dir.FullName, name);

    // ── 1 · one version source (NH2, N1) ─────────────────────────────────────

    [Fact]
    public void Version_EveryPlace_ShowsTheSameValue_FromTheDesktopAssembly()
    {
        var v = AppInfo.Version;
        Assert.False(string.IsNullOrWhiteSpace(v));
        Assert.DoesNotContain("+", v);                                            // display form, no commit id
        // the Desktop assembly's own version — not the test host's (which showed "15.0.0" in Settings)
        Assert.StartsWith(typeof(AppInfo).Assembly.GetName().Version!.ToString(3), v);

        Assert.Equal(v, UpdateChecker.GetCurrentVersion());
        Assert.Equal(v, new SettingsViewModel(new AdConnector(), P("credentials.dat")).CurrentVersion);
        Assert.Equal(v, ReportPdfRenderer.ShortVersion(ExportMetadata.AppVersion));   // PDF footers
        Assert.StartsWith(v, ExportMetadata.AppVersion);                               // .meta.txt keeps the build id
        Assert.Equal(AppInfo.BuildVersion, ExportMetadata.AppVersion);

        // MainViewModel.AppVersion (title bar) has no setter any more: nothing can pin a second value
        var appVersion = typeof(MainViewModel).GetProperty(nameof(MainViewModel.AppVersion))!;
        Assert.Null(appVersion.SetMethod);
    }

    [Fact]
    public async Task Version_UpdateCheck_ComparesAgainstTheSameValue()
    {
        var (update, diagnostic) = await new UpdateChecker(new HttpClient(new NotFound())).CheckAsync();
        Assert.Null(update);
        Assert.Contains($"installed={AppInfo.Version}", diagnostic);
    }

    [Theory]
    [InlineData("2.9.0+2692a5c", "2.9.0", "2.9.0")]
    [InlineData("3.0.0-rc1+abc", "3.0.0-rc1", "3.0.0")]
    [InlineData("0.0.0-dev", "0.0.0-dev", "0.0.0")]   // CI dev build: every release counts as newer, as before
    public void Version_DisplayAndComparablePart(string build, string display, string comparable)
    {
        Assert.Equal(display, AppInfo.Display(build));
        Assert.Equal(Version.Parse(comparable), AppInfo.Comparable(build));
    }

    private sealed class NotFound : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    // ── 2 · short titles outside the card (NM3) ──────────────────────────────

    private static AdFinding F(string category, int objects, string? title = null) => new()
    {
        Category = category, Severity = FindingSeverity.High, Count = objects,
        Title = title ?? "Enabled user accounts with a servicePrincipalName (krbtgt excluded).",
        Objects = Enumerable.Range(0, objects).Select(i => new AffectedObject
        {
            Name = $"user{i:D2}", Type = AffectedObjectType.User, Sid = $"S-1-5-21-1-2-3-{1000 + i}",
            DistinguishedName = $"CN=user{i:D2},OU=Staff,DC=contoso,DC=local",
        }).ToList(),
    };

    [Fact]
    public void ShortTitles_FixFirst_Diff_UserDetail_FullTitleAsTooltip()
    {
        var kerb  = F("KerberoastableAccounts", 3);
        var short_ = FindingCatalog.Get("KerberoastableAccounts")!.ShortTitle;
        Assert.Equal("Kerberoastable user accounts", short_);

        var fix = DashboardViewModel.FixFirstOf([kerb], null).Single();
        Assert.Equal(short_, fix.Title);
        Assert.Contains(kerb.Title, fix.ToolTipText);
        Assert.Equal("3 objects", fix.ObjectsText);

        var diff = new ScanDiff
        {
            NewFindings      = [kerb],
            ChangedFindings  = [new ScanChange(kerb, +1)],
            ResolvedFindings = [kerb],
        };
        var rows = DashboardViewModel.DiffRowsOf(diff, [kerb]);
        Assert.All(rows, r => Assert.Equal(short_, r.Title));
        Assert.All(rows, r => Assert.Equal(kerb.Title, r.ToolTipText));
        Assert.Equal("+1 object", rows[1].DeltaText);                       // singular, no "(s)"

        var row = new AffectedFindingRow(kerb);
        Assert.Equal(short_, row.Title);
        Assert.Equal(kerb.Title, row.FullTitle);

        // a rule the catalog does not know keeps its own title
        Assert.Equal("Something new", FindingTitles.Short(F("NoSuchRule", 1, "Something new")));
    }

    [Fact]
    public void UserDetail_AffectedFindingRows_FollowTheFindings()
    {
        var vm = new UserDetailViewModel(null) { AffectedFindings = [F("KerberoastableAccounts", 1)] };
        Assert.Equal(["Kerberoastable user accounts"], vm.AffectedFindingRows.Select(r => r.Title));
        Assert.Equal(1, vm.FindingCount);
    }

    // ── 2 · failed checks: one hint per view (H7) ────────────────────────────

    [Fact]
    public void Dashboard_FailedChecks_SaidOnce_InTheBanner()
    {
        var vm = new DashboardViewModel(new AdScanner(new AdConnector()), new ExceptionStore(P("ex.json")),
                                        new ScoreHistoryStore(P("h.json")));
        vm.ScoreResult = new ScoreResult(40, true, true, 10, 10, 1.0, []);        // upper bound
        Assert.Equal("May be lower — some checks could not run.", vm.ScoreMayBeLowerText);   // nothing else says it

        vm.Checks = [new CheckResult("ExpiredPasswords", "DH-USR-003", CheckStatus.Failed, "LDAP timeout", 0)];
        Assert.True(vm.HasFailedChecks);
        Assert.Equal("1 check could not run — the score may be lower.", vm.FailedChecksTitle);   // the banner
        Assert.Equal("", vm.ScoreMayBeLowerText);                                             // not again under the score
        Assert.DoesNotContain("did not look", vm.FailedChecksDetail);                        // reworded sentence
    }

    // ── 2 · counts without "(s)" (NN1) ───────────────────────────────────────

    [Fact]
    public void UiTexts_NoParenthesisPlural()
    {
        // Known, outside this story's file ownership (reported as open): the shell's cached-results
        // status (MainViewModel) and the unreadable-expiry warning of the user list (UserBrowserViewModel).
        string[] open = ["MainViewModel.cs", "UserBrowserViewModel.cs"];
        var root = ReadOnlyGuardTests.FindDesktopSourceDir();
        var files = Directory.EnumerateFiles(Path.Combine(root, "ViewModels"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "Views"), "*.xaml", SearchOption.AllDirectories))
            .Where(f => !open.Contains(Path.GetFileName(f)));
        var plural = new Regex(@"\w\(s\)");
        var problems = new List<string>();
        foreach (var file in files)
            foreach (var (line, n) in File.ReadLines(file).Select((l, i) => (l, i + 1)))
            {
                var code = line.TrimStart();
                if (code.StartsWith("//") || code.StartsWith("<!--")) continue;
                if (plural.IsMatch(code)) problems.Add($"{Path.GetFileName(file)}:{n}: {code}");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── 3 · chips only for deviations (NM1, NM2) ─────────────────────────────

    [Fact]
    public void Chips_NormalStateIsPlainText()
    {
        Assert.Null(CellChips.Enabled(true));
        Assert.Equal(new CellChip("Disabled", Tone.Warn), CellChips.Enabled(false));
        Assert.Null(CellChips.GpoStatus("Active"));
        Assert.Equal(Tone.Warn, CellChips.GpoStatus("Orphaned")!.Value.Kind);

        var users = Assert.Single(UserColumns.Grid, c => c.Header == "Enabled");
        Assert.Null(ChipColumns.For(users, new AdUser { IsEnabled = true }));
        Assert.NotNull(ChipColumns.For(users, new AdUser { IsEnabled = false }));
        var computers = Assert.Single(ViewColumns.Computers, c => c.Header == "Enabled");
        Assert.Null(ChipColumns.For(computers, new AdComputer { IsEnabled = true }));
    }

    [Fact]
    public void DataQuality_LevelWords_AreNotSeverities()
    {
        var severities = Enum.GetNames<FindingSeverity>();
        foreach (var level in Enum.GetValues<DataQualityLevel>())
            Assert.DoesNotContain(DataQualityRow.TextOf(level), severities);
        Assert.Equal("Sparse", DataQualityRow.TextOf(DataQualityLevel.Low));
    }

    // ── 4 · finding card (NM4, H3) ───────────────────────────────────────────

    private FindingsViewModel FindingsVm() =>
        new(new ExceptionStore(P("exceptions.json")), new AcknowledgeStore(P("acknowledged.json")));

    [Fact]
    public void ObjectsTable_AsTallAsItsRows_UpToTen()
    {
        Assert.True(FindingsViewModel.TableHeightFor(3) < FindingsViewModel.TableHeightFor(10));
        Assert.Equal(FindingsViewModel.TableHeightFor(10), FindingsViewModel.TableHeightFor(400));
        Assert.Equal(FindingsViewModel.TableHeightFor(1), FindingsViewModel.TableHeightFor(0));   // header + one row

        var vm = FindingsVm();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.LoadFindings([F("KerberoastableAccounts", 3)]);
        vm.SelectedFinding = vm.Findings[0];
        Assert.Equal(FindingsViewModel.TableHeightFor(3), vm.ObjectsTableHeight);
        Assert.Contains(nameof(FindingsViewModel.ObjectsTableHeight), changed);
    }

    [Fact]
    public void ExceptionForm_FoldedUntilAddException_ClosesOnCancelAndOnAnotherFinding()
    {
        var vm = FindingsVm();
        vm.LoadFindings([F("KerberoastableAccounts", 3), F("AsRepRoasting", 1)]);
        vm.SelectedFinding = vm.Findings.Single(f => f.Category == "KerberoastableAccounts");
        Assert.False(vm.ShowExceptionForm);
        Assert.True(vm.ShowExceptionOpener);
        Assert.False(vm.OpenExceptionFormCommand.CanExecute(null));        // no object selected yet

        vm.ObjectsTable.SelectedItem = vm.SelectedFinding.Objects[0];
        Assert.True(vm.OpenExceptionFormCommand.CanExecute(null));
        vm.OpenExceptionFormCommand.Execute(null);
        Assert.True(vm.ShowExceptionForm);
        Assert.False(vm.ShowExceptionOpener);

        vm.ExceptionReason = "half typed";
        vm.CancelExceptionFormCommand.Execute(null);
        Assert.False(vm.ShowExceptionForm);
        Assert.Equal("", vm.ExceptionReason);

        vm.OpenExceptionFormCommand.Execute(null);
        vm.SelectedFinding = vm.Findings.Single(f => f.Category == "AsRepRoasting");
        Assert.False(vm.ShowExceptionForm);

        // saving closes it as well
        vm.SelectedFinding = vm.Findings.Single(f => f.Category == "KerberoastableAccounts");
        vm.ObjectsTable.SelectedItem = vm.SelectedFinding.Objects[1];
        vm.OpenExceptionFormCommand.Execute(null);
        vm.ExceptionReason = "service account, ticket 4711";
        vm.AddExceptionCommand.Execute(null);
        Assert.False(vm.ShowExceptionForm);
    }

    [Fact]
    public void Card_HowToFix_FollowsTheObjects_FormFolded()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm = FindingsVm();
            vm.LoadFindings([F("KerberoastableAccounts", 3)]);
            vm.SelectedFinding = vm.Findings[0];
            var view = Laid(new FindingsView { DataContext = vm }, 1280, 2000);

            var form = (FrameworkElement)view.FindName("ExceptionForm");
            if (form.Visibility == Visibility.Visible) problems.Add("exception form is open by default");
            var opener = (FrameworkElement)view.FindName("OpenExceptionFormButton");
            if (opener.Visibility != Visibility.Visible) problems.Add("'Add exception…' not shown");

            var host = (FrameworkElement)view.FindName("ObjectsTableHost");
            if (Math.Abs(host.ActualHeight - FindingsViewModel.TableHeightFor(3)) > 0.5)
                problems.Add($"objects table {host.ActualHeight:0} px, expected {FindingsViewModel.TableHeightFor(3):0} (3 rows)");

            var fix = Find<TextBlock>(view).FirstOrDefault(t => t.Text == "HOW TO FIX");
            if (fix is null) { problems.Add("'HOW TO FIX' missing"); return; }
            double Bottom(FrameworkElement e) => e.TransformToAncestor(view).Transform(new Point(0, e.ActualHeight)).Y;
            double Top(FrameworkElement e)    => e.TransformToAncestor(view).Transform(new Point()).Y;
            var actions = (FrameworkElement)view.FindName("ExceptionActions");
            if (Top(fix) < Bottom(host)) problems.Add("'HOW TO FIX' above the objects table");
            // only the exception buttons row (and the section gap) lie between the objects and the fix
            if (Top(fix) - Bottom(host) > actions.ActualHeight + 40)
                problems.Add($"'HOW TO FIX' starts {Top(fix) - Bottom(host):0} px below the objects table");

            vm.ObjectsTable.SelectedItem = vm.SelectedFinding!.Objects[0];
            vm.OpenExceptionFormCommand.Execute(null);
            Laid(view, 1280, 2000);
            if (form.Visibility != Visibility.Visible) problems.Add("form does not open on 'Add exception…'");
            if (opener.Visibility == Visibility.Visible) problems.Add("'Add exception…' still shown with the form open");
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── helpers (as in RedesignR4Tests) ──────────────────────────────────────

    private static T Laid<T>(T e, int w, int h) where T : FrameworkElement
    {
        if (e.Parent is not Border host)
        {
            host = new Border { Child = e };
        }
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
