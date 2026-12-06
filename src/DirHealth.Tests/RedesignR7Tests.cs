using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.ViewModels;
using DirHealth.Desktop.Views.Login;
using DirHealth.Desktop.Views.Settings;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// Story R7 (design review 2026-12-06: M14, N5, open point R1a): login window and Settings.
/// Login — logo + product line, form inputs 12 px in / 32 px high, error state on the inputs,
/// Sign in primary, Cancel ghost, "Remember credentials" CheckBox, read-only hint, theme colours
/// only via DynamicResource. Settings — one page with four sections, toggle only for the setting
/// that applies at once, styled links, update result as a Banner, dark edit menus.
/// What it does NOT check: the look itself (01-login*, 21-settings-* previews, human review), real
/// mouse input, and the credential logic (SettingsRememberTests, CredentialStoreTests — unchanged).
/// </summary>
[Collection(WpfUiCollection.Name)]
public sealed class RedesignR7Tests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("dh-r7-");
    public void Dispose() => _dir.Delete(recursive: true);

    private SettingsViewModel SettingsVm() =>
        new(new AdConnector { Domain = "contoso.local", Username = @"CONTOSO\adm.jwagner" },
            Path.Combine(_dir.FullName, "credentials.dat"));

    // ── XAML source rules ────────────────────────────────────────────────────

    // R1a open point: LoginWindow had 8 StaticResource references to theme colours — ThemeManager
    // swaps the theme at runtime, so they must be DynamicResource. Same rule for Settings; no hex.
    [Theory]
    [InlineData("Login/LoginWindow.xaml")]
    [InlineData("Settings/SettingsView.xaml")]
    public void Xaml_ThemeColours_OnlyDynamic_NoHex(string file)
    {
        var xaml = File.ReadAllText(Path.Combine(DesktopDir(), "Views", file));
        var themeKeys = XDocument.Load(Path.Combine(DesktopDir(), "Resources", "Themes", "Dark.xaml")).Root!
            .Elements().Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")))
            .Where(k => k is not null).ToHashSet();
        Assert.NotEmpty(themeKeys);
        var staticTheme = Regex.Matches(xaml, @"\{StaticResource\s+(\w+)\}").Select(m => m.Groups[1].Value)
            .Where(themeKeys.Contains).ToList();
        Assert.True(staticTheme.Count == 0, $"{file}: StaticResource on theme keys: {string.Join(", ", staticTheme)}");
        Assert.DoesNotMatch(@"=""#[0-9A-Fa-f]{3,8}""", xaml);
        // minimum type size 11 (tokens): no literal FontSize below 11
        foreach (Match m in Regex.Matches(xaml, @"FontSize=""(\d+)"""))
            Assert.True(int.Parse(m.Groups[1].Value) >= 11, $"{file}: FontSize {m.Groups[1].Value}");
    }

    // ── form inputs (M14) ───────────────────────────────────────────────────

    // Text starts ~12 px inside the border (was ~23: DarkTextBox applied its Padding twice) and the
    // box is ControlHeight high (was 44).
    [Fact]
    public void FormInputs_TextIndent12_Height32()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var box = new TextBox { Style = (Style)Application.Current.FindResource("FormTextBox"), Text = "contoso.local", Width = 300 };
            var pwd = new PasswordBox { Style = (Style)Application.Current.FindResource("FormPasswordBox"), Password = "x", Width = 300 };
            var old = new TextBox { Style = (Style)Application.Current.FindResource("DarkTextBox"), Text = "contoso.local", Width = 300 };
            var panel = new StackPanel { Children = { box, pwd, old } };
            Laid(panel, 400, 200);

            Assert.Equal(32, box.ActualHeight, 0.5);
            Assert.Equal(32, pwd.ActualHeight, 0.5);
            var indent    = TextIndent(box);
            var oldIndent = TextIndent(old);
            Assert.InRange(indent, 9, 14);
            Assert.InRange(TextIndent(pwd), 9, 14);
            Assert.True(oldIndent > indent + 6, $"control: DarkTextBox indent {oldIndent:0.0}, form {indent:0.0}");
        });
    }

    // left edge of the text view inside the control (internal type, found by name)
    private static double TextIndent(Control c)
    {
        var view = Descendants(c).OfType<FrameworkElement>().FirstOrDefault(e => e.GetType().Name == "TextBoxView")
                   ?? throw new InvalidOperationException($"{c.GetType().Name}: no TextBoxView");
        return view.TransformToAncestor(c).Transform(new Point(0, 0)).X;
    }

    // ── login (M14) ─────────────────────────────────────────────────────────

    [Fact]
    public void Login_BrandButtonsAndReadOnlyHint()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var (_, w) = UiPreviewTests.LoginScreen(new LoginViewModel(new AdConnector()));
            Assert.Equal("Read-only Active Directory health check", ((TextBlock)w.FindName("ProductLine")).Text);
            Assert.NotNull(Find<Image>((DependencyObject)w.FindName("Brand")).SingleOrDefault());

            var signIn = (Button)w.FindName("SignInButton");
            var cancel = (Button)w.FindName("CancelButton");
            Assert.True(signIn.IsDefault);
            Assert.Same(Application.Current.FindResource("PrimaryButton"), signIn.Style);
            Assert.Same(Application.Current.FindResource("GhostButton"), cancel.Style);
            Assert.Equal("Sign in", AutomationProperties.GetName(signIn));
            Assert.Equal("Cancel", cancel.Content);

            // Remember credentials: a CheckBox with the implicit style (takes effect with Sign in, M1)
            var remember = (CheckBox)w.FindName("RememberBox");
            Assert.Equal(DependencyProperty.UnsetValue, remember.ReadLocalValue(FrameworkElement.StyleProperty));
            Assert.Equal("Remember credentials", remember.Content);

            var hint = Find<TextBlock>((DependencyObject)w.FindName("ReadOnlyHint")).Select(t => t.Text).ToList();
            Assert.Contains("Read-only — DirHealth never writes to Active Directory.", hint);
        });
    }

    [Fact]
    public void Login_ErrorState_MarksInputs_AndShowsMessage()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm = new LoginViewModel(new AdConnector());
            var (screen, w) = UiPreviewTests.LoginScreen(vm);
            var inputs = new Control[] { (Control)w.FindName("DomainInput"), (Control)w.FindName("UsernameInput"), (Control)w.FindName("PasswordBox") };
            var error  = (FrameworkElement)w.FindName("ErrorPanel");

            Laid(screen, 1100, 700);
            Assert.All(inputs, i => Assert.Null(i.Tag));
            Assert.Equal(Visibility.Collapsed, error.Visibility);

            vm.ErrorMessage = "Please enter a username.";
            Laid(screen, 1100, 700);
            Assert.All(inputs, i => Assert.Equal("error", i.Tag));
            Assert.Equal(Visibility.Visible, error.Visibility);
            Assert.Equal("Please enter a username.", ((TextBlock)w.FindName("ErrorText")).Text);
            // border of an unfocused input = input.error
            var bd = (Border)inputs[1].Template.FindName("Bd", inputs[1]);
            Assert.Same(Application.Current.FindResource("InputErrorBrush"), bd.BorderBrush);

            vm.ErrorMessage = "";
            Laid(screen, 1100, 700);
            Assert.All(inputs, i => Assert.Null(i.Tag));
        });
    }

    // The password pre-fill (remembered credentials) still reaches the PasswordBox — unchanged code path
    [Fact]
    public void Login_RememberedPassword_PrefillsPasswordBox()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm = new LoginViewModel(new AdConnector()) { Password = "from-store" };
            var w  = new LoginWindow(vm);
            Assert.Equal("from-store", ((PasswordBox)w.FindName("PasswordBox")).Password);
            ((PasswordBox)w.FindName("PasswordBox")).Password = "typed";
            Assert.Equal("typed", vm.Password);
        });
    }

    // ── settings (N5) ───────────────────────────────────────────────────────

    [Fact]
    public void Settings_OnePage_FourSections_NoSectionNavigation()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm   = SettingsVm();
            var view = Laid(new SettingsView { DataContext = vm }, 1100, 640);
            foreach (var (section, heading) in new[] { ("Connection", "Connection"), ("Schedule", "Scheduled scan"),
                                                        ("Updates", "Updates"), ("About", "About DirHealth") })
            {
                var card = view.SectionElement(section);
                Assert.NotNull(card);
                Assert.Equal(Visibility.Visible, card!.Visibility);
                Assert.Equal(heading, ((TextBlock)view.FindName(section + "Heading")).Text);
            }
            Assert.Equal("Settings", Find<PageHeader>(view).Single().Title);
            // the old third navigation level is gone (nothing bound to SelectSectionCommand)
            Assert.DoesNotContain(Find<Button>(view), b => ReferenceEquals(b.Command, vm.SelectSectionCommand));
        });
    }

    // Advisor rule: toggle only where a change applies at once (auto-scan → OnScheduleChanged);
    // "Remember credentials" applies with Save → stays a CheckBox.
    [Fact]
    public void Settings_ToggleOnlyForImmediateSetting()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm    = SettingsVm();
            var calls = 0;
            vm.OnScheduleChanged = (_, _) => calls++;
            var view  = Laid(new SettingsView { DataContext = vm }, 1280, 760);
            var toggleStyle = Application.Current.FindResource("ToggleSwitch");

            var toggles = Find<CheckBox>(view).Where(c => ReferenceEquals(c.Style, toggleStyle)).ToList();
            var toggle  = Assert.Single(toggles);
            Assert.Equal("Auto-scan in background", toggle.Content);
            toggle.IsChecked = true;
            Assert.True(vm.AutoScanEnabled);
            Assert.Equal(1, calls);   // applied at once, no Save

            var remember = Find<CheckBox>(view).Single(c => (c.Content as string) == "Remember credentials");
            Assert.Equal(DependencyProperty.UnsetValue, remember.ReadLocalValue(FrameworkElement.StyleProperty));
        });
    }

    [Fact]
    public void Settings_CommandsStayBound_LinksStyled_UpdateBanner()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm   = SettingsVm();
            var view = Laid(new SettingsView { DataContext = vm }, 1280, 760);
            var commands = Find<Button>(view).Select(b => b.Command).ToList();
            Assert.Contains(vm.SaveCommand, commands);
            Assert.Contains(vm.TestConnectionCommand, commands);
            Assert.Contains(vm.CheckForUpdatesCommand, commands);
            Assert.Same(Application.Current.FindResource("PrimaryButton"), ((Button)view.FindName("SaveButton")).Style);

            // links: implicit Hyperlink style, no local colour
            var links = ((TextBlock)view.FindName("Links")).Inlines.OfType<Hyperlink>().ToList();
            Assert.Equal(3, links.Count);
            Assert.All(links, l => Assert.Equal(DependencyProperty.UnsetValue, l.ReadLocalValue(TextElement.ForegroundProperty)));
            Assert.All(links, l => Assert.Same(Application.Current.FindResource(typeof(Hyperlink)), l.Style));

            // update result: hidden when empty, info banner, error banner when the check failed
            var banner = (Banner)view.FindName("UpdateBanner");
            Assert.Equal(Visibility.Collapsed, banner.Visibility);
            vm.UpdateStatusText = "Up to date (installed=3.0.0, latest=3.0.0)";
            Laid(view, 1280, 760);
            Assert.Equal(Visibility.Visible, banner.Visibility);
            Assert.Equal(BannerKind.Info, banner.Kind);
            Assert.Equal(vm.UpdateStatusText, banner.Title);
            vm.UpdateStatusText = "Check failed: HttpRequestException: no route";
            Assert.Equal(BannerKind.Error, banner.Kind);
        });
    }

    [Theory]
    [InlineData("Checking…", BannerKind.Info)]
    [InlineData("Up to date (installed=3.0.0, latest=3.0.0)", BannerKind.Info)]
    [InlineData("Update found: 3.1.0", BannerKind.Info)]
    [InlineData("No releases published yet (installed=3.0.0)", BannerKind.Info)]
    [InlineData("GitHub API returned 403", BannerKind.Error)]
    [InlineData("Exception: TaskCanceledException: timeout", BannerKind.Error)]
    [InlineData("Check failed: HttpRequestException: no route", BannerKind.Error)]
    public void UpdateBannerKind_ErrorOnlyForFailedChecks(string text, BannerKind expected) =>
        Assert.Equal(expected, SettingsViewModel.UpdateBannerKind(text));

    [Fact]
    public void Settings_PasswordPrefill_AndSectionSelection_StillWork()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var vm   = SettingsVm();
            vm.Password = "secret";
            var view = new SettingsView { DataContext = vm };
            var pwd  = (PasswordBox)view.FindName("PasswordInput");
            Assert.Equal("secret", pwd.Password);
            pwd.Password = "changed";
            Assert.Equal("changed", vm.Password);

            // a second DataContext must not leave the first VM subscribed (leak rule)
            var other = SettingsVm();
            view.DataContext = other;
            vm.SelectedSection = "About";     // no exception, no effect on the view
            other.SelectedSection = "About";
            Assert.Equal("About", other.SelectedSection);
        });
    }

    // Dark edit menus on every input (white system menu before)
    [Fact]
    public void Inputs_HaveDarkEditMenus()
    {
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var dark = Application.Current.FindResource("DarkContextMenu");
            var (screen, _) = UiPreviewTests.LoginScreen(new LoginViewModel(new AdConnector()));
            var settings = Laid(new SettingsView { DataContext = SettingsVm() }, 1280, 760);
            Laid(screen, 1100, 700);
            foreach (var root in new FrameworkElement[] { screen, settings })
            {
                var inputs = Find<Control>(root).Where(c => c is TextBox or PasswordBox).Where(c => c.TemplatedParent is null).ToList();
                Assert.NotEmpty(inputs);
                Assert.All(inputs, i => Assert.Same(dark, i.ContextMenu?.Style));
                var menus = inputs.Select(i => i.ContextMenu).ToList();
                Assert.Equal(menus.Count, menus.Distinct().Count());   // one instance per input
                foreach (var i in inputs.OfType<PasswordBox>())
                    Assert.Equal(new ICommand[] { ApplicationCommands.Paste }, i.ContextMenu!.Items.OfType<MenuItem>().Select(m => m.Command).ToArray());
            }
        });
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    internal static T Laid<T>(T e, int w, int h) where T : FrameworkElement
    {
        e.Width = w; e.Height = h;
        e.Measure(new Size(w, h));
        e.Arrange(new Rect(0, 0, w, h));
        e.UpdateLayout();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        e.UpdateLayout();
        return e;
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject =>
        Descendants(root).OfType<T>();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            var n = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
            for (var i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static string DesktopDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DirHealth.Desktop")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DirHealth.Desktop");
    }
}

// R7 layout guard + the login screen builder shared with the preview run
public partial class UiPreviewTests
{
    /// <summary>Login window content on a screen-sized backdrop (the window itself is never shown).
    /// Returns the backdrop and the window — named elements are found through the window's name scope.</summary>
    internal static (Grid Screen, LoginWindow Window) LoginScreen(LoginViewModel vm)
    {
        var login = new LoginWindow(vm);
        var root  = (UIElement)login.Content;
        login.Content = null;
        var card = new Border
        {
            Width = 440, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = Brush("BackgroundBrush"), BorderBrush = Brush("BorderBrush"), BorderThickness = new Thickness(1),
            Child = root, DataContext = vm,
        };
        return (new Grid { Background = new SolidColorBrush(Color.FromRgb(0x1b, 0x1f, 0x27)), Children = { card } }, login);
    }

    // Login complete (brand, fields, Remember, error, Sign in, Cancel, read-only hint) — also with an
    // error message; Settings: every section heading and Save without scrolling.
    [Fact]
    public void R7_LoginAndSettings_KeyContentVisible_AtSupportedSizes()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var tmp = Directory.CreateTempSubdirectory("dh-r7-layout-").FullName;
            try
            {
                var d     = new PreviewData();
                var app   = BuildApp(d, tmp);
                var shell = BuildShell(app);
                var m     = app.Main;
                foreach (var (w, h) in Sizes)
                {
                    foreach (var withError in new[] { false, true })
                    {
                        var vm = new LoginViewModel(new AdConnector()) { Domain = "contoso.local", Username = @"CONTOSO\adm.jwagner" };
                        if (withError) vm.ErrorMessage = @"contoso.local\CONTOSO\adm.jwagner is not a member of Domain Admins.";
                        var (screen, login) = LoginScreen(vm);
                        Settle(screen, w, h);
                        var names = new List<string> { "Brand", "FormTitle", "DomainInput", "UsernameInput", "PasswordBox",
                                                       "RememberBox", "CancelButton", "SignInButton", "ReadOnlyHint" };
                        if (withError) names.Add("ErrorPanel");
                        foreach (var name in names)
                            CheckVisible(screen, (FrameworkElement)login.FindName(name), screen,
                                         $"login{(withError ? " (error)" : "")} {name} {w}x{h}", problems);
                    }

                    foreach (var section in new[] { "Connection", "About" })
                    {
                        Show(app, shell, new Scene("settings", m.Settings, () => m.Settings.SelectedSection = section), w, h);
                        var view = Find<SettingsView>(shell, _ => true).Single();
                        foreach (var name in new[] { "ConnectionHeading", "ScheduleHeading", "UpdatesHeading", "AboutHeading", "SaveButton", "AutoScanToggle", "IntervalBox" })
                            CheckVisible(shell, (FrameworkElement)view.FindName(name), view, $"settings ({section}) {name} {w}x{h}", problems);
                    }
                }
            }
            finally { RedesignR2Tests.TryDelete(tmp); }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
