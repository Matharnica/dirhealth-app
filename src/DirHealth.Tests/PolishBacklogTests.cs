using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Checks;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.Views.ComputerDetail;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// UI backlog after the redesign (2026-12-07): start size fitted to the work area, real plurals instead of
/// "(s)", ISO date in the DatePicker also under focus, event log level colour from the numeric EventType.
/// The KPI label guard ("PASSWORD NEVER E…" at 960 px) is in the UiPreviewTests part below.
/// What it does NOT check: a real first start on a 1366×768 @ 125 % screen (SystemParameters.WorkArea is
/// read from the OS — the fit is tested with given work areas), real keyboard typing into the DatePicker
/// (DatePicker.Text runs the same parse as focus loss / Enter), a German Windows WMI provider.
/// </summary>
[Collection(WpfUiCollection.Name)]
public sealed class PolishBacklogTests
{
    // ── 1. start size ────────────────────────────────────────────────────

    private static WindowStateData Saved(double w, double h, double left = 40, double top = 30) =>
        new() { Width = w, Height = h, Left = left, Top = top, FromFile = true };

    [Fact]
    public void FirstStart_SmallScreen_90PercentOfWorkArea_NotBelowMinimum()
    {
        // 1366×768 at 125 % ≈ 1093×574 logical px → 983 wide, 516 would be below the 560 minimum
        var r = WindowPlacement.Fit(new WindowStateData(), 1093, 574);
        Assert.Equal(983, r.Width);
        Assert.Equal(560, r.Height);
        Assert.True(double.IsNaN(r.Left) && double.IsNaN(r.Top), "first start must be centred");
    }

    [Fact]
    public void FirstStart_LargeScreen_KeepsDefault1100x700()
    {
        var r = WindowPlacement.Fit(new WindowStateData(), 1920, 1040);
        Assert.Equal((1100.0, 700.0), (r.Width, r.Height));
    }

    [Fact]
    public void FirstStart_MidScreen_LimitedPerAxis()
    {
        // 1280×720 at 100 % (work area 1280×680): width stays 1100, height 612 (90 %)
        var r = WindowPlacement.Fit(new WindowStateData(), 1280, 680);
        Assert.Equal((1100.0, 612.0), (r.Width, r.Height));
    }

    [Fact]
    public void SavedState_FitsTheWorkArea_KeptWithPosition()
    {
        var r = WindowPlacement.Fit(Saved(1200, 800), 1920, 1040);
        Assert.Equal((1200.0, 800.0, 40.0, 30.0), (r.Width, r.Height, r.Left, r.Top));
    }

    [Fact]
    public void SavedState_LargerThanWorkArea_FittedAndCentred()
    {
        var r = WindowPlacement.Fit(Saved(1400, 900), 1093, 574);
        Assert.Equal((1093.0, 574.0), (r.Width, r.Height));
        Assert.True(double.IsNaN(r.Left) && double.IsNaN(r.Top), "a shrunk window must be centred again");
    }

    [Fact]
    public void SavedState_WorkAreaBelowMinimum_StaysAtMinimum()
    {
        var r = WindowPlacement.Fit(Saved(1000, 600), 800, 500);
        Assert.Equal((960.0, 560.0), (r.Width, r.Height));
    }

    [Fact]
    public void SavedState_Maximized_IsKept()
    {
        var s = Saved(1200, 800);
        s.Maximized = true;
        Assert.True(WindowPlacement.Fit(s, 1093, 574).Maximized);
    }

    [Theory]
    [InlineData(double.NaN, 700)]
    [InlineData(0, 700)]
    [InlineData(-5, 700)]
    public void SavedState_Invalid_TreatedAsFirstStart(double w, double h)
    {
        var r = WindowPlacement.Fit(Saved(w, h), 1093, 574);
        Assert.Equal((983.0, 560.0), (r.Width, r.Height));
    }

    [Fact]
    public void UnknownWorkArea_Defaults()
    {
        var r = WindowPlacement.Fit(new WindowStateData(), 0, double.NaN);
        Assert.Equal((1100.0, 700.0), (r.Width, r.Height));
    }

    [Fact]
    public void Placement_Minimum_MatchesMainWindowXaml()
    {
        var xaml = File.ReadAllText(Path.Combine(ReadOnlyGuardTests.FindDesktopSourceDir(), "MainWindow.xaml"));
        Assert.Contains($"MinWidth=\"{WindowPlacement.MinWidth}\"", xaml);
        Assert.Contains($"MinHeight=\"{WindowPlacement.MinHeight}\"", xaml);
        var code = File.ReadAllText(Path.Combine(ReadOnlyGuardTests.FindDesktopSourceDir(), "MainWindow.xaml.cs"));
        Assert.Contains("WindowPlacement.Fit(", code);
        Assert.Contains("SystemParameters.WorkArea", code);
    }

    [Fact]
    public void FromFile_IsNotWrittenToJson()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Saved(1200, 800));
        Assert.DoesNotContain("FromFile", json);
    }

    // ── 3. real plurals ──────────────────────────────────────────────────

    [Fact]
    public void ExpiryNotice_OneUser_Singular()
    {
        var notice = UserBrowserViewModel.ExpiryNotice([new AdUser { PasswordExpiryState = CheckLogic.PasswordExpiryState.Unreadable }]);
        Assert.NotNull(notice);
        Assert.Contains("1 of 1 user —", notice);
        Assert.DoesNotContain("(s)", notice);
    }

    [Fact]
    public void ExpiryNotice_SeveralUsers_Plural()
    {
        var users = new List<AdUser>
        {
            new() { PasswordExpiryState = CheckLogic.PasswordExpiryState.Unreadable },
            new() { PasswordExpiryState = CheckLogic.PasswordExpiryState.NoExpiry },
        };
        Assert.Contains("1 of 2 users —", UserBrowserViewModel.ExpiryNotice(users));
    }

    // No "(s)" in a visible string of the view models and views. Scan texts (finding titles) are AD/scan
    // logic and not part of this guard (AdScanner*.cs is outside ViewModels/ and Views/).
    [Fact]
    public void NoParenthesisedPlurals_InViewModelsAndViews()
    {
        var root  = ReadOnlyGuardTests.FindDesktopSourceDir();
        var files = new[] { "ViewModels", "Views" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 20, $"only {files.Count} files found — wrong folder?");
        var literal = new Regex("\"[^\"\\r\\n]*[A-Za-z]\\(s\\)[^\"\\r\\n]*\"");
        var hits = files.SelectMany(f => File.ReadLines(f).Select((l, i) => (f, i, l)))
                        .Where(x => !x.l.TrimStart().StartsWith("//", StringComparison.Ordinal) && literal.IsMatch(x.l))
                        .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}: {x.l.Trim()}")
                        .ToList();
        Assert.True(hits.Count == 0, string.Join("\n", hits));
    }

    // ── 4. DatePicker: ISO with and without focus ────────────────────────

    [Fact]
    public void IsoDate_Culture_HasIsoShortDate()
    {
        Assert.Contains(IsoDate.CultureName, IsoDate.Candidates);
        Assert.Equal("yyyy-MM-dd", CultureInfo.GetCultureInfo(IsoDate.CultureName).DateTimeFormat.ShortDatePattern);
        Assert.Equal(IsoDate.CultureName, IsoDate.Language.IetfLanguageTag, ignoreCase: true);
    }

    [Fact]
    public void IsoDate_Pick_SkipsCandidatesWithoutIsoPattern()
    {
        Assert.Equal("sv-SE", IsoDate.Pick(["en-US", "de-DE", "sv-SE"]));
        Assert.Equal("sv-SE", IsoDate.Pick(["sv-SE"]));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void DatePicker_EditableText_IsIso_AndIsoInputParses(string threadCulture)
    {
        ViewSmokeTests.OnSta(() =>
        {
            var before = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(threadCulture);
            try
            {
                ViewSmokeTests.EnsureResources();
                // inside a host, like in a view: the implicit style (and so the template) applies there
                var dp   = new DatePicker();
                var host = new Border { Child = dp };
                RedesignR7Tests.Laid(host, 160, 32);
                Assert.NotNull(dp.Template);
                dp.SelectedDate = new DateTime(2027, 1, 31);
                RedesignR7Tests.Laid(host, 160, 32);

                // the editable text (what the field shows under focus) and the read-only copy are the same
                var box = (DatePickerTextBox)dp.Template.FindName("PART_TextBox", dp);
                Assert.Equal("2027-01-31", box.Text);
                Assert.Equal("2027-01-31", dp.Text);
                Assert.Equal("2027-01-31", ((TextBlock)dp.Template.FindName("IsoText", dp)).Text);

                // typed ISO date: DatePicker.Text runs the same parse as focus loss / Enter
                dp.Text = "2027-02-15";
                Assert.Equal(new DateTime(2027, 2, 15), dp.SelectedDate);
                Assert.Equal("2027-02-15", box.Text);
            }
            finally { CultureInfo.CurrentCulture = before; }
        });
    }

    // ── 5. event log level: numeric EventType first ──────────────────────

    [Theory]
    [InlineData(1, "Fehler", Tone.Critical)]
    [InlineData(2, "Warnung", Tone.Warn)]
    [InlineData(3, "Informationen", Tone.Info)]
    [InlineData(4, "Überwachung erfolgreich", Tone.Ok)]
    [InlineData(5, "Überwachung gescheitert", Tone.Critical)]
    [InlineData(3, "Error", Tone.Info)]          // the number wins over the text
    [InlineData(0, "Fehler", Tone.Critical)]     // no type → German text
    [InlineData(0, "Warnung", Tone.Warn)]
    [InlineData(0, "Informationen", Tone.Info)]
    [InlineData(0, "Error", Tone.Critical)]      // no type → English text
    [InlineData(0, "something", Tone.Neutral)]
    [InlineData(9, null, Tone.Neutral)]
    public void EventLevel_Tone_FromEventType(int eventType, string? level, Tone tone) =>
        Assert.Equal(tone, EventLevelToneConverter.For(new WmiEventLogEntry { EventType = eventType, Level = level ?? "" }));

    [Fact]
    public void EventLevel_Converter_TakesTheRow()
    {
        var c = new EventLevelToneConverter();
        Assert.Equal(Tone.Warn, c.Convert(new WmiEventLogEntry { EventType = 2, Level = "Warnung" }, typeof(Tone), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Tone.Critical, c.Convert("Error", typeof(Tone), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Tone.Neutral, c.Convert(null!, typeof(Tone), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void EventLog_ViewAndWmiQuery_UseEventType()
    {
        var root = ReadOnlyGuardTests.FindDesktopSourceDir();
        var xaml = File.ReadAllText(Path.Combine(root, "Views", "ComputerDetail", "ComputerDetailView.xaml"));
        Assert.Contains("Kind=\"{Binding Mode=OneWay, Converter={StaticResource EventLevelTone}}\"", xaml);
        var wmi = File.ReadAllText(Path.Combine(root, "Core", "AD", "AdWmiClient.cs"));
        Assert.Contains("SELECT TimeGenerated, Type, EventType, SourceName, Message FROM Win32_NTLogEvent", wmi);
        Assert.Contains("\" AND EventType=1\"", wmi);
        Assert.DoesNotContain("AND Type=", wmi);   // the localized Type text is no filter any more
    }
}

public partial class UiPreviewTests
{
    // ── Backlog 2026-12-07: no KPI label cut on any page at any rendered size ──
    // ("PASSWORD NEVER E…" on Users at 960×560). Same scenes and sizes as the ui-previews PNGs.
    [Fact]
    public void Backlog_KpiLabels_NotCut_OnAnyPage()
    {
        var problems = new List<string>();
        var checkedTiles = 0;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-kpi-labels-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                foreach (var scene in Scenes(app, d).Where(s => s.Sizes is null))
                    foreach (var (w, h) in Sizes.Concat(PreviewOnlySizes))
                    {
                        Show(app, shell, scene, w, h);
                        foreach (var t in Find<KpiTile>(shell, _ => true))
                        {
                            if (!VisibleUpTo(t, shell) || t.ActualWidth < 1) continue;   // row hidden (detail open)
                            var label = (TextBlock)t.Template.FindName("PART_Label", t);
                            checkedTiles++;
                            if (IsCut(label))
                                problems.Add($"{scene.Name} {w}x{h}: KPI label '{label.Text}' cut ({label.ActualWidth:0} px)");
                        }
                    }
            }
            catch (Exception ex) { problems.Add(ex.ToString()); }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch (IOException) { /* temp folder, best effort */ }
            }
        });
        // denominator: the Users KPI row alone has 4 tiles × 4 sizes
        Assert.True(checkedTiles >= 16, $"only {checkedTiles} KPI tiles checked");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
