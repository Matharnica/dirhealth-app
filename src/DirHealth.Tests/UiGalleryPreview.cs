using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Views.Dashboard;
using DirHealth.Desktop.Views.UserBrowser;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// R1a gallery (design review 2026-12-06, story R1a): every base control in every state of its
/// state matrix, the colour/type tokens, very long labels at 1100 px, and the two export dialogs
/// that use the implicit CheckBox/RadioButton styles. Rendered as 00-gallery-*.png / 00-dialog-*.png
/// with the other previews (UI_PREVIEW_DIR); the state check below runs always.
///
/// How the states are produced:
///   real     — pressed (ButtonBase.SetIsPressed via reflection), checked/mixed, disabled,
///              error (Validation.MarkInvalid on a real binding), empty.
///   simulated — hover and keyboard focus: WPF sets IsMouseOver/IsKeyboardFocused only with a real
///              mouse/keyboard in a shown window. The test reads the control's own template (or style)
///              trigger for that property and applies exactly its setters to the named parts, so the
///              picture shows what the trigger does — but not that WPF fires it.
/// What it does NOT check: animations, the DatePicker drop-down as a popup (the calendar is rendered
/// on its own), the focus ring of real keyboard navigation through a view, high contrast, DPI.
/// </summary>
public partial class UiPreviewTests
{
    private const int CellW = 200, CellH = 56, LabelW = 150;

    private static readonly string[] GalleryStates =
        ["normal", "hover", "pressed", "focus", "checked", "mixed", "disabled", "disabled+checked", "error", "empty"];

    private sealed record GalleryCell(string Control, string State, Border Cell);

    // binding sources for the error state (Validation needs a real BindingExpression)
    private sealed class DateSource { public DateTime? Date { get; set; } = new DateTime(2026, 12, 15); }
    private sealed class TextSource { public string Text { get; set; } = "svc-backup"; }

    // ── always-run check: each state looks different from "normal" ──────────
    [Fact]
    public void Gallery_EveryControlState_LooksDifferentFromNormal()
    {
        var problems = new List<string>();
        var checkedCount = 0;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            foreach (var group in BuildGalleryCells().GroupBy(c => c.Control))
            {
                var normal = group.SingleOrDefault(c => c.State == "normal");
                if (normal is null) { problems.Add($"{group.Key}: no normal state"); continue; }
                var reference = Pixels(normal.Cell);
                foreach (var cell in group.Where(c => c.State != "normal"))
                {
                    checkedCount++;
                    if (Pixels(cell.Cell).SequenceEqual(reference))
                        problems.Add($"{group.Key}: '{cell.State}' looks exactly like 'normal'");
                }
            }
        });
        Assert.True(checkedCount >= 35, $"only {checkedCount} states compared");   // denominator: the matrix did not shrink
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // Long labels wrap inside the window instead of running out of it (1100 px = smallest size)
    [Fact]
    public void Gallery_LongLabels_WrapInside1100px()
    {
        var problems = new List<string>();
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var root = BuildLongTextPanel();
            Layout(root, 1100, 700);
            foreach (var c in Descendants(root).OfType<ToggleButton>().Where(t => t is CheckBox or RadioButton))
            {
                var r = c.TransformToAncestor(root).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
                if (r.Right > 1100.5) problems.Add($"{c.GetType().Name} runs out: right edge {r.Right:0}");
                if (c.ActualHeight < 30) problems.Add($"{c.GetType().Name} did not wrap (height {c.ActualHeight:0})");
            }
        });
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── scenes for RenderAll ─────────────────────────────────────────────────
    // h = null → height from the content at width w
    private static IEnumerable<(string Name, int W, int? H, Func<FrameworkElement> Build)> GalleryScenes()
    {
        yield return ("00-gallery-states", LabelW + CellW * GalleryStates.Length + 32, null, BuildStateGallery);
        yield return ("00-gallery-tokens-1280", 1280, null, BuildTokenGallery);
        yield return ("00-gallery-long-text-1100x700", 1100, 700, BuildLongTextPanel);
        // R1b composite components (UiGalleryComponents.cs)
        yield return ("00-gallery-components-states", ComponentStateGalleryWidth, null, BuildComponentStateGallery);
        yield return ("00-gallery-components-variants-1280", 1280, null, BuildComponentVariantGallery);
        yield return ("00-gallery-components-long-text-1100x700", 1100, 700, BuildComponentLongText);
        yield return ("00-dialog-report-export-1100x700", 1100, 700, () => DialogOnBackdrop(new ReportExportDialog()));
        yield return ("00-dialog-user-export-1100x700", 1100, 700, () => DialogOnBackdrop(new UserExportDialog(37, 1250)));
    }

    private static int AutoHeight(FrameworkElement root, int w)
    {
        root.Measure(new Size(w, double.PositiveInfinity));
        return (int)Math.Ceiling(root.DesiredSize.Height);
    }

    // ── the state matrix ─────────────────────────────────────────────────────
    private static List<GalleryCell> BuildGalleryCells()
    {
        var cells = new List<GalleryCell>();
        var group = 0;

        void Add(string control, string state, Func<FrameworkElement> make, Action<FrameworkElement>? set = null)
        {
            var element = make();
            element.HorizontalAlignment = HorizontalAlignment.Left;
            element.VerticalAlignment   = VerticalAlignment.Center;
            var cell = new Border { Width = CellW, Height = CellH, Padding = new Thickness(10, 6, 10, 6), Child = element };
            cell.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            Layout(cell, CellW, CellH);               // applies the template
            set?.Invoke(element);
            Layout(cell, CellW, CellH);
            Flush();
            cells.Add(new GalleryCell(control, state, cell));
        }

        Button Primary()   => new() { Content = "Export…", Style = (Style)Res("PrimaryButton") };
        Button Secondary() => new() { Content = "Cancel",  Style = (Style)Res("SecondaryButton") };
        foreach (var (name, make) in new (string, Func<FrameworkElement>)[] { ("PrimaryButton", Primary), ("SecondaryButton", Secondary) })
        {
            Add(name, "normal",   make);
            Add(name, "hover",    make, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
            Add(name, "pressed",  make, e => Press((ButtonBase)e));
            Add(name, "focus",    make, e => Simulate((Control)e, UIElement.IsKeyboardFocusedProperty));
            Add(name, "disabled", make, e => e.IsEnabled = false);
        }

        CheckBox Check() => new() { Content = "Remember credentials" };
        Add("CheckBox", "normal",           Check);
        Add("CheckBox", "hover",            Check, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
        Add("CheckBox", "pressed",          Check, e => Press((ButtonBase)e));
        Add("CheckBox", "focus",            Check, e => Simulate((Control)e, UIElement.IsKeyboardFocusedProperty));
        Add("CheckBox", "checked",          Check, e => ((CheckBox)e).IsChecked = true);
        Add("CheckBox", "mixed",            Check, e => { ((CheckBox)e).IsThreeState = true; ((CheckBox)e).IsChecked = null; });
        Add("CheckBox", "disabled",         Check, e => e.IsEnabled = false);
        Add("CheckBox", "disabled+checked", Check, e => { ((CheckBox)e).IsChecked = true; e.IsEnabled = false; });

        RadioButton Radio() => new() { Content = "Full report", GroupName = $"gallery-{group++}" };
        Add("RadioButton", "normal",           Radio);
        Add("RadioButton", "hover",            Radio, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
        Add("RadioButton", "pressed",          Radio, e => Press((ButtonBase)e));
        Add("RadioButton", "focus",            Radio, e => Simulate((Control)e, UIElement.IsKeyboardFocusedProperty));
        Add("RadioButton", "checked",          Radio, e => ((RadioButton)e).IsChecked = true);
        Add("RadioButton", "disabled",         Radio, e => e.IsEnabled = false);
        Add("RadioButton", "disabled+checked", Radio, e => { ((RadioButton)e).IsChecked = true; e.IsEnabled = false; });

        DatePicker Date()
        {
            var dp = new DatePicker { Width = 160 };
            dp.SetBinding(DatePicker.SelectedDateProperty, new Binding(nameof(DateSource.Date)) { Source = new DateSource() });
            return dp;
        }
        Add("DatePicker", "normal",   Date);
        Add("DatePicker", "hover",    Date, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
        Add("DatePicker", "focus",    Date, e => Simulate((Control)e, UIElement.IsKeyboardFocusWithinProperty));
        Add("DatePicker", "disabled", Date, e => e.IsEnabled = false);
        Add("DatePicker", "error",    Date, e => MarkInvalid(e, DatePicker.SelectedDateProperty));
        Add("DatePicker", "empty",    () => new DatePicker { Width = 160 });

        TextBox Text()
        {
            var tb = new TextBox { Width = 180, Style = (Style)Res("DarkTextBox"), Tag = "Search users" };
            tb.SetBinding(TextBox.TextProperty, new Binding(nameof(TextSource.Text)) { Source = new TextSource() });
            return tb;
        }
        Add("TextBox", "normal",   Text);
        Add("TextBox", "hover",    Text, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
        Add("TextBox", "focus",    Text, e => Simulate((Control)e, UIElement.IsFocusedProperty));
        Add("TextBox", "disabled", Text, e => e.IsEnabled = false);
        Add("TextBox", "error",    Text, e => MarkInvalid(e, TextBox.TextProperty));
        Add("TextBox", "empty",    () => new TextBox { Width = 180, Style = (Style)Res("DarkTextBox"), Tag = "Search users" });

        PasswordBox Pwd() => new() { Width = 180, Style = (Style)Res("DarkPasswordBox"), Password = new string('x', 12) };
        Add("PasswordBox", "normal",   Pwd);
        Add("PasswordBox", "hover",    Pwd, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
        Add("PasswordBox", "focus",    Pwd, e => Simulate((Control)e, UIElement.IsFocusedProperty));
        Add("PasswordBox", "disabled", Pwd, e => e.IsEnabled = false);

        TextBlock Link() => new() { FontSize = 12, Inlines = { new Hyperlink(new Run("dirhealth.app")) } };
        static Hyperlink LinkOf(FrameworkElement e) => (Hyperlink)((TextBlock)e).Inlines.FirstInline;
        Add("Hyperlink", "normal",   Link);
        Add("Hyperlink", "hover",    Link, e => SimulateStyle(LinkOf(e), ContentElement.IsMouseOverProperty));
        Add("Hyperlink", "focus",    Link, e => SimulateStyle(LinkOf(e), ContentElement.IsKeyboardFocusedProperty));
        Add("Hyperlink", "disabled", Link, e => LinkOf(e).IsEnabled = false);

        return cells;
    }

    private static FrameworkElement BuildStateGallery()
    {
        var cells = BuildGalleryCells();
        var grid  = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelW) });
        foreach (var _ in GalleryStates) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellW) });

        var title = Caption("R1a base controls × states   (hover / focus: the control's own trigger setters applied — see UiGalleryPreview.cs)", 13);
        Grid.SetColumnSpan(title, GalleryStates.Length + 1);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(title);

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < GalleryStates.Length; i++)
            Place(grid, Caption(GalleryStates[i], 11), 1, i + 1);

        var row = 2;
        foreach (var control in cells.Select(c => c.Control).Distinct())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellH + 4) });
            Place(grid, Caption(control, 12), row, 0);
            for (var i = 0; i < GalleryStates.Length; i++)
            {
                var cell = cells.SingleOrDefault(c => c.Control == control && c.State == GalleryStates[i]);
                Place(grid, cell is null ? Caption("—", 11) : cell.Cell, row, i + 1);
            }
            row++;
        }
        return Backdrop(grid);
    }

    // Colour tokens (status / state / banner next to severity), type scale, selected vs hover,
    // calendar month + year view, ScrollViewer corner
    private static FrameworkElement BuildTokenGallery()
    {
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(Caption("R1a tokens — Dark.xaml / Tokens.xaml", 13));

        // type scale
        foreach (var (style, sample) in new[]
                 {
                     ("TextDisplay", "37"), ("TextTitle", "Findings"), ("TextHeading", "Kerberoastable accounts"),
                     ("TextBody", "Service accounts with an SPN can be attacked offline."),
                     ("TextBodyStrong", "svc-backup"), ("TextCaption", "Last scan 2026-12-06 09:14"),
                     ("TextOverline", "OPTIONAL COLUMNS"), ("TextMono", "CN=svc-backup,OU=Service,DC=contoso,DC=local"),
                 })
            root.Children.Add(Row(Caption(style, 11), new TextBlock { Text = sample, Style = (Style)Res(style) }));

        // severity (SeverityPalette, unchanged) next to status / state / banners (new)
        var sev = new WrapPanel();
        foreach (var s in Enum.GetValues<FindingSeverity>())
        {
            var badge = new Border { Style = (Style)Res("SeverityBadge"), DataContext = new AdFinding { Severity = s }, Margin = new Thickness(0, 0, 8, 0) };
            badge.Child = new TextBlock { Text = s.ToString(), Style = (Style)Res("SeverityBadgeText") };
            sev.Children.Add(badge);
        }
        root.Children.Add(Row(Caption("severity (unchanged)", 11), sev));

        var chips = new WrapPanel();
        foreach (var (fg, bg, text) in new[]
                 {
                     ("StatusOkBrush", "StatusOkBackgroundBrush", "✓ Enabled"),
                     ("StatusWarnBrush", "StatusWarnBackgroundBrush", "! Expires in 9 days"),
                     ("StatusInfoBrush", "StatusInfoBackgroundBrush", "i Cached result"),
                     ("StatusNeutralBrush", "StatusNeutralBackgroundBrush", "– Disabled"),
                     ("StateFailedBrush", "StateFailedBackgroundBrush", "⊘ Check failed — not run"),
                     ("StateNotApplicableBrush", "StateNotApplicableBackgroundBrush", "n/a Not applicable"),
                 })
            chips.Children.Add(Chip(fg, bg, text));
        root.Children.Add(Row(Caption("status / state", 11), chips));

        foreach (var (accent, bg, text) in new[]
                 {
                     ("BannerErrorBrush", "BannerErrorBackgroundBrush", "Error — LDAP server dc01.contoso.local is not reachable."),
                     ("StatusWarnBrush", "BannerWarnBackgroundBrush", "Warning — results are from a cached scan (3 days old)."),
                     ("StatusInfoBrush", "BannerInfoBackgroundBrush", "Info — 2 rules are excepted for this object."),
                     ("StateFailedBrush", "BannerFailedBackgroundBrush", "1 check could not run — see Findings › Failed checks. Not a finding."),
                 })
            root.Children.Add(Row(Caption(bg.Replace("BackgroundBrush", ""), 11), Banner(accent, bg, text)));

        // backgrounds: hover vs selected vs disabled, input border
        var swatches = new WrapPanel();
        foreach (var (bg, text) in new[]
                 {
                     ("NavHoverBrush", "hover row"), ("SelectedBackgroundBrush", "selected row"),
                     ("DisabledBackgroundBrush", "disabled"), ("BackgroundBrush", "background"), ("SurfaceBrush", "surface"),
                 })
        {
            var b = new Border { Width = 150, Height = 32, Margin = new Thickness(0, 0, 8, 0), Child = Caption(text, 12) };
            b.SetResourceReference(Border.BackgroundProperty, bg);
            b.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            b.BorderThickness = new Thickness(bg == "SurfaceBrush" ? 1 : 0);
            swatches.Children.Add(b);
        }
        root.Children.Add(Row(Caption("backgrounds", 11), swatches));

        var muted = new TextBlock { Text = "text.muted — secondary metadata, never required information", FontSize = 12 };
        muted.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        root.Children.Add(Row(Caption("text.muted", 11), muted));

        // calendar (the DatePicker drop-down) — month and year view; ScrollViewer corner
        var extras = new StackPanel { Orientation = Orientation.Horizontal };
        var month = new Calendar { Style = (Style)Res("DarkCalendar"), DisplayDate = new DateTime(2026, 12, 1), SelectedDate = new DateTime(2026, 12, 15), Margin = new Thickness(0, 0, 16, 0) };
        var year  = new Calendar { Style = (Style)Res("DarkCalendar"), DisplayDate = new DateTime(2026, 12, 1), SelectedDate = new DateTime(2026, 12, 15), DisplayMode = CalendarMode.Year, Margin = new Thickness(0, 0, 16, 0) };
        var scroll = new ScrollViewer
        {
            Width = 220, Height = 120, HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible, VerticalAlignment = VerticalAlignment.Top,
            Content = new TextBlock { Text = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"CN=Very long distinguished name {i},OU=Users,DC=contoso,DC=local")), FontSize = 12 },
        };
        ((TextBlock)scroll.Content).SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var scrollFrame = new Border { BorderThickness = new Thickness(1), Child = scroll, VerticalAlignment = VerticalAlignment.Top };
        scrollFrame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        scrollFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        extras.Children.Add(month);
        extras.Children.Add(year);
        extras.Children.Add(scrollFrame);
        root.Children.Add(Row(Caption("calendar · scroll corner", 11), extras));

        return Backdrop(root);
    }

    // Very long labels at the smallest supported width (1100 px)
    private static FrameworkElement BuildLongTextPanel()
    {
        const string longText =
            "Include the description attribute of every user object in the export, even though descriptions often contain " +
            "passwords, ticket numbers or personal notes that the report reader should never see — tick only if the audit needs it";
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Caption("R1a long labels at 1100 px", 13));
        panel.Children.Add(new CheckBox { Content = longText, Margin = new Thickness(0, 12, 0, 0) });
        panel.Children.Add(new CheckBox { Content = new TextBlock { Text = "(wrapping TextBlock) " + longText, TextWrapping = TextWrapping.Wrap }, IsChecked = true, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new RadioButton { Content = new TextBlock { Text = "Full — " + longText, TextWrapping = TextWrapping.Wrap }, IsChecked = true, GroupName = "long", Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new RadioButton { Content = "Summary — " + longText, GroupName = "long", Margin = new Thickness(0, 8, 0, 0) });
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(new Button { Content = "Export the complete findings work list with every object, exception and reference (CSV, filtered)", Style = (Style)Res("PrimaryButton"), Margin = new Thickness(0, 0, 8, 8) });
        buttons.Children.Add(new Button { Content = "Cancel and discard every change made in this dialog", Style = (Style)Res("SecondaryButton"), Margin = new Thickness(0, 0, 8, 8), IsEnabled = false });
        panel.Children.Add(buttons);
        var inputs = new WrapPanel();
        inputs.Children.Add(new TextBox { Width = 320, Style = (Style)Res("DarkTextBox"), Text = longText, Margin = new Thickness(0, 0, 8, 0) });
        inputs.Children.Add(new DatePicker { Width = 140, SelectedDate = new DateTime(2027, 1, 31) });
        panel.Children.Add(inputs);
        var links = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 12 };
        links.Inlines.Add(new Hyperlink(new Run("https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/plan/security-best-practices/implementing-least-privilege-administrative-models")));
        panel.Children.Add(links);
        return Backdrop(panel);
    }

    // Dialog window content on a screen-sized backdrop, like the login preview
    private static FrameworkElement DialogOnBackdrop(Window dialog)
    {
        var content = (UIElement)dialog.Content;
        dialog.Content = null;
        var card = new Border
        {
            Width = dialog.Width, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = dialog.Background, BorderThickness = new Thickness(1), Child = content,
        };
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        return new Grid { Background = new SolidColorBrush(Color.FromRgb(0x1b, 0x1f, 0x27)), Children = { card } };
    }

    // ── state helpers ────────────────────────────────────────────────────────

    // Applies the setters of the control template's trigger for `property` == true to the named parts.
    private static void Simulate(Control c, DependencyProperty property)
    {
        c.ApplyTemplate();
        var template = c.Template ?? throw new InvalidOperationException($"{c.GetType().Name}: no template");
        var trigger  = template.Triggers.OfType<Trigger>().LastOrDefault(t => t.Property == property && IsTrue(t.Value))
                       ?? throw new InvalidOperationException($"{c.GetType().Name}: template has no {property.Name} trigger");
        foreach (var s in trigger.Setters.OfType<Setter>())
        {
            var target = s.TargetName is null ? c
                : template.FindName(s.TargetName, c) as DependencyObject
                  ?? throw new InvalidOperationException($"{c.GetType().Name}: template part '{s.TargetName}' missing");
            target.SetValue(s.Property, Resolve(c, s.Value));
        }
    }

    // Same for a style trigger (Hyperlink has no template)
    private static void SimulateStyle(FrameworkContentElement e, DependencyProperty property)
    {
        var style   = (Style)Application.Current.FindResource(e.GetType());
        var trigger = style.Triggers.OfType<Trigger>().LastOrDefault(t => t.Property == property && IsTrue(t.Value))
                      ?? throw new InvalidOperationException($"{e.GetType().Name}: style has no {property.Name} trigger");
        foreach (var s in trigger.Setters.OfType<Setter>())
            e.SetValue(s.Property, s.Value is DynamicResourceExtension d ? e.FindResource(d.ResourceKey) : Resolve(new Border(), s.Value));
    }

    private static bool IsTrue(object? v) => v is true || (v is string s && bool.TryParse(s, out var b) && b);

    // Setter values from BAML: DynamicResource stays a DynamicResourceExtension; a StaticResource may
    // be kept as WPF's internal DeferredReference until first use — resolve that the way WPF does.
    private static object? Resolve(FrameworkElement fe, object? value)
    {
        if (value is DynamicResourceExtension d) return fe.FindResource(d.ResourceKey);
        if (value is null || !value.GetType().FullName!.Contains("DeferredReference")) return value;
        for (var t = value.GetType(); t is not null; t = t.BaseType)
        {
            var get = t.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)
                       .FirstOrDefault(m => m.Name == "GetValue" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum);
            if (get is not null) return get.Invoke(value, [Enum.ToObject(get.GetParameters()[0].ParameterType, 0)]);
        }
        throw new InvalidOperationException($"cannot resolve setter value of type {value.GetType().FullName}");
    }

    // IsPressed is real: ButtonBase.SetIsPressed is protected, the trigger then fires as on a click
    private static void Press(ButtonBase b) =>
        (typeof(ButtonBase).GetMethod("SetIsPressed", BindingFlags.NonPublic | BindingFlags.Instance)
         ?? throw new MissingMethodException(nameof(ButtonBase), "SetIsPressed")).Invoke(b, [true]);

    private static void MarkInvalid(FrameworkElement e, DependencyProperty p)
    {
        var be = e.GetBindingExpression(p) ?? throw new InvalidOperationException($"{e.GetType().Name}: no binding on {p.Name}");
        Validation.MarkInvalid(be, new ValidationError(new ExceptionValidationRule(), be, "invalid value", null));
    }

    private static int[] Pixels(FrameworkElement e)
    {
        var bmp = new RenderTargetBitmap((int)e.Width, (int)e.Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(e);
        var px = new int[bmp.PixelWidth * bmp.PixelHeight];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        return px;
    }

    // ── small builders ───────────────────────────────────────────────────────

    private static object Res(string key) => Application.Current.FindResource(key);

    private static TextBlock Caption(string text, double size)
    {
        var t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4), TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        return t;
    }

    private static void Place(Grid g, UIElement e, int row, int col)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        g.Children.Add(e);
    }

    private static Grid Row(UIElement label, UIElement content)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Place(g, label, 0, 0);
        Place(g, content, 0, 1);
        return g;
    }

    private static Border Chip(string fg, string bg, string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold };
        t.SetResourceReference(TextBlock.ForegroundProperty, fg);
        var b = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 8, 0), Child = t };
        b.SetResourceReference(Border.BackgroundProperty, bg);
        return b;
    }

    private static Border Banner(string accent, string bg, string text)
    {
        var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 10, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, accent);
        var t = new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var dock = new DockPanel { Children = { bar, t } };
        DockPanel.SetDock(bar, Dock.Left);
        var b = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Child = dock, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        b.SetResourceReference(Border.BackgroundProperty, bg);
        return b;
    }

    private static Border Backdrop(UIElement content)
    {
        var b = new Border { Child = content };
        b.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
        return b;
    }
}
