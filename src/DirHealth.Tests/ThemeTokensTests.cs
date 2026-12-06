using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml.Linq;
using DirHealth.Desktop.Core.Theme;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Resource contract of story R1a (design review 2026-12-06, advisor B): App.xaml merges
/// Tokens → theme → Styles → Strings → Icons; <see cref="ThemeManager"/> replaces the theme at its
/// index (it used to remove it and append it behind Styles.xaml); theme colours are referenced with
/// DynamicResource from the shared resources; the central tokens and the implicit base-control
/// styles resolve.
/// What it does NOT check: how the controls look (UiPreviewTests gallery), Light.xaml (parked),
/// DynamicResource propagation into already-built elements (WPF's own mechanism), and C# code that
/// reads theme brushes (FindResource in code-behind is a lookup at call time, not a XAML reference).
/// Since the view stories R2–R7 the DynamicResource rule covers every XAML file of the app, the views
/// included — there is no exception list (wave 2 integration: LoginWindow was the last one).
/// </summary>
[Collection(WpfUiCollection.Name)]
public class ThemeTokensTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void AppXaml_MergesTokens_ThenTheme_ThenStyles()
    {
        var order = ViewSmokeTests.AppXamlDictionaries();
        int Pos(string part) => order.ToList().FindIndex(s => s.Contains(part, StringComparison.OrdinalIgnoreCase));

        Assert.True(Pos("/Tokens.xaml") >= 0, string.Join(", ", order));
        Assert.True(Pos("/Themes/") > Pos("/Tokens.xaml"), string.Join(", ", order));
        Assert.True(Pos("/Styles.xaml") > Pos("/Themes/"), string.Join(", ", order));
        Assert.Single(order, s => s.Contains("/Themes/", StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith("Dark.xaml", order[Pos("/Themes/")]);   // Light stays parked
    }

    [Fact]
    public void ThemeManager_ReplacesThemeAtItsIndex_AndResourcesResolve()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var dicts  = Application.Current.Resources.MergedDictionaries;
            var before = Sources(dicts);
            var index  = ThemeManager.IndexOf(dicts, "/Themes/");
            Assert.True(index >= 0, string.Join(", ", before));
            var old = dicts[index];

            ThemeManager.Apply("dark");

            Assert.Equal(before, Sources(dicts));                 // same dictionaries, same order
            Assert.NotSame(old, dicts[index]);                     // … and the theme really is a new instance
            Assert.Same(dicts[index]["BackgroundBrush"], Application.Current.FindResource("BackgroundBrush"));
            var fresh = new Border();
            fresh.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
            Assert.Same(dicts[index]["BackgroundBrush"], fresh.Background);

            // Without a theme it goes directly before the styles, not to the end
            dicts.RemoveAt(index);
            ThemeManager.Apply("dark");
            Assert.Equal(before, Sources(dicts));

            AssertCentralResourcesResolve();
        });
    }

    private static void AssertCentralResourcesResolve()
    {
        string[] keys =
        [
            // theme colours (Dark.xaml), incl. the R1a tokens
            "BackgroundBrush", "SurfaceBrush", "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush",
            "InputBorderBrush", "InputErrorBrush", "SelectedBackgroundBrush", "DisabledBackgroundBrush",
            "DisabledForegroundBrush", "StatusOkBrush", "StatusWarnBrush", "StatusInfoBrush", "StatusNeutralBrush",
            "StateFailedBrush", "StateNotApplicableBrush", "BannerErrorBackgroundBrush", "BannerWarnBackgroundBrush",
            "BannerInfoBackgroundBrush", "BannerFailedBackgroundBrush",
            // theme-independent tokens (Tokens.xaml)
            "FontFamilyUi", "FontFamilyMono", "FontSizeBody", "FontSizeTitle", "SpaceL", "PagePadding",
            "RadiusControl", "ControlHeight", "TableRowHeight",
            // fixed colours + styles (Styles.xaml)
            "AccentBrush", "AccentPressedBrush", "PrimaryButton", "SecondaryButton", "DarkCalendar", "TextTitle",
        ];
        var missing = keys.Where(k => Application.Current.TryFindResource(k) is null).ToList();
        Assert.True(missing.Count == 0, "missing: " + string.Join(", ", missing));

        foreach (var type in new[] { typeof(CheckBox), typeof(RadioButton), typeof(DatePicker), typeof(Hyperlink), typeof(ScrollViewer) })
            Assert.True(Application.Current.TryFindResource(type) is Style, $"no implicit style for {type.Name}");
    }

    private static List<string> Sources(IEnumerable<ResourceDictionary> dicts) =>
        dicts.Select(d => d.Source?.OriginalString ?? "(inline)").ToList();

    // Theme colours are DynamicResource everywhere — shared resources and views: ThemeManager swaps
    // the theme dictionary, and a StaticResource would keep the old instance (advisor B). No exception
    // list: the last view exception (LoginWindow) went with R7.
    [Fact]
    public void AllXaml_ReferencesThemeColours_OnlyDynamically()
    {
        var themeKeys = Keys(Path.Combine(ResourcesDir(), "Themes", "Dark.xaml"));
        Assert.Contains("BackgroundBrush", themeKeys);   // the parse found the keys
        var hits = new List<string>();
        var app = Path.GetDirectoryName(ResourcesDir())!;
        var shared = new[] { "Styles.xaml", "Tokens.xaml", "Strings.xaml", "Icons.xaml" }.Concat(ComponentFiles())
            .Select(f => Path.Combine(ResourcesDir(), f));
        // every other XAML file of the app except the theme dictionaries themselves (they define the keys)
        var views = Directory.GetFiles(app, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}Resources{Path.DirectorySeparatorChar}"));
        var files = shared.Concat(views).ToList();
        // denominator: shared resources + six components + the views (LoginWindow, MainWindow included)
        Assert.True(files.Count >= 30, $"{files.Count} files");
        Assert.Contains(files, f => f.EndsWith("LoginWindow.xaml", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("MainWindow.xaml", StringComparison.Ordinal));
        foreach (var path in files)
        {
            var file  = Path.GetRelativePath(app, path);
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
                foreach (Match m in Regex.Matches(lines[i], @"\{StaticResource\s+(\w+)\}|<StaticResource\s+ResourceKey=""(\w+)"""))
                {
                    var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                    if (themeKeys.Contains(key)) hits.Add($"{file}:{i + 1} StaticResource {key}");
                }
        }
        Assert.True(hits.Count == 0, string.Join("\n", hits));
    }

    // Tokens.xaml holds no colours — those depend on the theme and belong to Dark.xaml
    [Fact]
    public void Tokens_HoldNoColours()
    {
        var colourTypes = new[] { "Color", "SolidColorBrush", "LinearGradientBrush", "RadialGradientBrush" };
        var found = XDocument.Load(Path.Combine(ResourcesDir(), "Tokens.xaml")).Root!.Elements()
            .Where(e => colourTypes.Contains(e.Name.LocalName))
            .Select(e => (string?)e.Attribute(X + "Key")).ToList();
        Assert.True(found.Count == 0, string.Join(", ", found));
    }

    // ── R1b: shared composite components ─────────────────────────────────────

    private static IEnumerable<string> ComponentFiles() =>
        Directory.GetFiles(Path.Combine(ResourcesDir(), "Components"), "*.xaml")
            .Select(f => Path.Combine("Components", Path.GetFileName(f))).OrderBy(f => f);

    // Every component file is merged in App.xaml, after Styles.xaml (they use its styles); a new
    // component file that is not merged would silently fall back to WPF's default look.
    [Fact]
    public void AppXaml_MergesEveryComponent_AfterStyles()
    {
        var order = ViewSmokeTests.AppXamlDictionaries().ToList();
        var styles = order.FindIndex(s => s.EndsWith("/Styles.xaml", StringComparison.OrdinalIgnoreCase));
        var components = ComponentFiles().Select(f => "Resources/" + f.Replace('\\', '/')).ToList();
        Assert.Equal(6, components.Count);
        foreach (var c in components)
        {
            var at = order.FindIndex(s => s.Equals(c, StringComparison.OrdinalIgnoreCase));
            Assert.True(at > styles, $"{c} not merged after Styles.xaml: {string.Join(", ", order)}");
        }
    }

    // Components carry no colour of their own: no hex values, no named colours — tokens only
    // (severity via SeverityPalette brushes, status/state/banner via the theme).
    [Fact]
    public void Components_HoldNoHardCodedColours()
    {
        var hits = new List<string>();
        foreach (var file in ComponentFiles().Concat(Directory.GetFiles(Path.Combine(ResourcesDir(), "Components"), "*.cs")
                                                         .Select(f => Path.Combine("Components", Path.GetFileName(f)))))
        {
            var lines = File.ReadAllLines(Path.Combine(ResourcesDir(), file));
            for (var i = 0; i < lines.Length; i++)
                if (Regex.IsMatch(lines[i], @"#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{8}\b|Colors\.\w+|(Background|Foreground|Fill|Stroke|BorderBrush)=""(?!\{)(?!Transparent"")\w+"""))
                    hits.Add($"{file}:{i + 1}: {lines[i].Trim()}");
        }
        Assert.True(hits.Count == 0, string.Join("\n", hits));
    }

    private static HashSet<string> Keys(string file) =>
        XDocument.Load(file).Root!.Elements()
            .Select(e => (string?)e.Attribute(X + "Key")).OfType<string>().ToHashSet();

    private static string ResourcesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DirHealth.Desktop")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DirHealth.Desktop", "Resources");
    }
}
