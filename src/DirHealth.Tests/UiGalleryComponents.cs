using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Components;
// "Banner" alone is the token-gallery helper method in UiGalleryPreview.cs
using ComponentBanner = DirHealth.Desktop.Components.Banner;
using Xunit;

namespace DirHealth.Tests;

/// <summary>
/// R1b gallery: the shared composite components (Resources/Components) — every interactive
/// component in every state of its matrix, every variant of the display components, and very long
/// texts at the smallest width (1100 px). Rendered as 00-gallery-components-*.png with the other
/// previews (UI_PREVIEW_DIR); the two checks below run always.
/// States are produced as in UiGalleryPreview.cs (pressed real, hover/focus = the template trigger's
/// setters applied). The open menu is the real DarkContextMenu, opened as a popup and captured into an image.
/// What it does NOT check: the menu as a popup window, real keyboard navigation through it, DPI.
/// </summary>
public partial class UiPreviewTests
{
    private const int WideCellW = 260;

    private static readonly string[] ComponentStates = ["normal", "hover", "pressed", "focus", "filled", "primary-disabled", "disabled"];

    // ── always-run checks ────────────────────────────────────────────────────
    [Fact]
    public void Gallery_EveryComponentState_LooksDifferentFromNormal()
    {
        var problems = new List<string>();
        var compared = 0;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            foreach (var group in BuildComponentCells().GroupBy(c => c.Control))
            {
                var normal = group.Single(c => c.State == "normal");
                var reference = Pixels(normal.Cell);
                foreach (var cell in group.Where(c => c.State != "normal"))
                {
                    compared++;
                    if (Pixels(cell.Cell).SequenceEqual(reference))
                        problems.Add($"{group.Key}: '{cell.State}' looks exactly like 'normal'");
                }
            }
        });
        Assert.True(compared >= 9, $"only {compared} states compared");   // denominator: the matrix did not shrink
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // Long texts wrap or trim inside 1100 px; the header's actions stay whole; nothing runs out
    [Fact]
    public void Gallery_ComponentLongText_StaysInside1100px()
    {
        var problems = new List<string>();
        var checkedCount = 0;
        ViewSmokeTests.OnSta(() =>
        {
            ViewSmokeTests.EnsureResources();
            var root = BuildComponentLongText();
            Layout(root, 1100, 700);
            Flush();
            Layout(root, 1100, 700);
            foreach (var c in Descendants(root).OfType<Control>().Where(c => c is PageHeader or KpiTile or ComponentBanner or StatusChip or SplitButton or SearchBox))
            {
                checkedCount++;
                var r = c.TransformToAncestor(root).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
                if (r.Right > 1100.5 || r.Width < 1) problems.Add($"{c.GetType().Name}: right edge {r.Right:0}, width {r.Width:0}");
            }
            foreach (var banner in Descendants(root).OfType<ComponentBanner>())
                if (banner.ActualHeight < 50) problems.Add($"Banner did not wrap (height {banner.ActualHeight:0})");
            foreach (var header in Descendants(root).OfType<PageHeader>())
            {
                if (header.ActualHeight < 60) problems.Add($"PageHeader title did not wrap (height {header.ActualHeight:0})");
                var split = Descendants(header).OfType<SplitButton>().Single();
                var r = split.TransformToAncestor(root).TransformBounds(new Rect(0, 0, split.ActualWidth, split.ActualHeight));
                if (r.Right > 1100.5 - 24 + 0.5) problems.Add($"header actions cut: right edge {r.Right:0}");
            }
        });
        Assert.True(checkedCount >= 9, $"only {checkedCount} components checked");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ── state matrix of the interactive components ───────────────────────────
    private static List<GalleryCell> BuildComponentCells()
    {
        var cells = new List<GalleryCell>();

        void Add(string control, string state, Func<FrameworkElement> make, Action<FrameworkElement>? set = null)
        {
            var element = make();
            element.HorizontalAlignment = HorizontalAlignment.Left;
            element.VerticalAlignment   = VerticalAlignment.Center;
            var cell = new Border { Width = WideCellW, Height = CellH, Padding = new Thickness(10, 6, 10, 6), Child = element };
            cell.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
            Layout(cell, WideCellW, CellH);
            set?.Invoke(element);
            Layout(cell, WideCellW, CellH);
            Flush();
            cells.Add(new GalleryCell(control, state, cell));
        }

        static Control Primary(FrameworkElement e) { ((Control)e).ApplyTemplate(); return (Control)((Control)e).Template.FindName("PART_Primary", e); }

        SplitButton Split() => new()
        {
            Content = "Export CSV", Command = new RelayCommand(() => { }),
            ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "CSV (all 5)" } } },
        };
        Add("SplitButton", "normal",           Split);
        Add("SplitButton", "hover",            Split, e => Simulate(Primary(e), UIElement.IsMouseOverProperty));
        Add("SplitButton", "pressed",          Split, e => Press((ButtonBase)Primary(e)));
        Add("SplitButton", "focus",            Split, e => Simulate(Primary(e), UIElement.IsKeyboardFocusedProperty));
        Add("SplitButton", "primary-disabled", () => new SplitButton
        {
            Content = "Export CSV", Command = new RelayCommand(() => { }, () => false),
            ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "CSV (all 5)" } } },
        });
        Add("SplitButton", "disabled",         Split, e => e.IsEnabled = false);

        SearchBox Search() => new() { Width = 230, Placeholder = "Filter by name, OS or DN" };
        Add("SearchBox", "normal",   Search);
        Add("SearchBox", "hover",    Search, e => Simulate((Control)e, UIElement.IsMouseOverProperty));
        Add("SearchBox", "focus",    Search, e => Simulate((Control)e, UIElement.IsKeyboardFocusWithinProperty));
        Add("SearchBox", "filled",   Search, e => ((TextBox)e).Text = "dc01");
        Add("SearchBox", "disabled", Search, e => e.IsEnabled = false);

        return cells;
    }

    private static int ComponentStateGalleryWidth => 2 * 24 + 110 + WideCellW * ComponentStates.Length + 16;

    private static FrameworkElement BuildComponentStateGallery()
    {
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(Caption("R1b interactive components × states   (hover / focus: the template trigger's setters applied — see UiGalleryComponents.cs)", 13));

        var cells = BuildComponentCells();
        var grid  = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        foreach (var _ in ComponentStates) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(WideCellW) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < ComponentStates.Length; i++) Place(grid, Caption(ComponentStates[i], 11), 0, i + 1);
        var row = 1;
        foreach (var control in cells.Select(c => c.Control).Distinct())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellH + 4) });
            Place(grid, Caption(control, 12), row, 0);
            for (var i = 0; i < ComponentStates.Length; i++)
            {
                var cell = cells.SingleOrDefault(c => c.Control == control && c.State == ComponentStates[i]);
                Place(grid, cell is null ? Caption("—", 11) : cell.Cell, row, i + 1);
            }
            row++;
        }
        root.Children.Add(grid);

        // the open export menu (real popup, captured), one item highlighted
        root.Children.Add(Row(Caption("SplitButton menu (open: 2nd item highlighted, Excel (all) disabled, last item checked)", 11), OpenMenuSnapshot()));
        return Backdrop(root);
    }

    // Display components: every variant at 1280 px
    private static FrameworkElement BuildComponentVariantGallery()
    {
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(Caption("R1b display components — every variant", 13));

        // PageHeader
        root.Children.Add(Row(Caption("PageHeader", 11), Header("Domain Controllers",
            "Domain controllers of this domain, their FSMO roles and whether their OS is still supported",
            "5 DC(s) — 2 on end-of-life OS")));
        root.Children.Add(Row(Caption("PageHeader (title only)", 11), Header("Findings", "", "")));

        // KpiTile variants
        var kpis = new UniformGrid { Rows = 1 };
        foreach (var (label, value, caption, accent, unavailable) in new (string, string, string, Tone, bool)[]
                 {
                     ("Domain controllers", "5", "in this domain", Tone.Neutral, false),
                     ("End-of-life OS", "2", "no more security updates", Tone.High, false),
                     ("Critical findings", "1", "fix first", Tone.Critical, false),
                     ("Expired passwords", "0", "all current", Tone.Ok, false),
                     ("Global catalogs", "0", "", Tone.Critical, true),
                 })
            kpis.Children.Add(new KpiTile { Label = label, Value = value, Caption = caption, Accent = accent, IsUnavailable = unavailable, Margin = new Thickness(0, 0, 12, 0) });
        root.Children.Add(Row(Caption("KpiTile (neutral · High · Critical · Ok · unavailable)", 11), kpis));

        // Banner kinds
        var banners = new StackPanel();
        banners.Children.Add(new ComponentBanner { Kind = BannerKind.Info,  Title = "2 rules are excepted for this object.", Detail = "Excepted findings stay visible but greyed out." });
        banners.Children.Add(new ComponentBanner { Kind = BannerKind.Warn,  Title = "Results are from a cached scan (3 days old).", ActionContent = "Run scan", ActionCommand = new RelayCommand(() => { }) });
        banners.Children.Add(new ComponentBanner { Kind = BannerKind.Error, Title = "LDAP server dc01.contoso.local is not reachable.", Detail = "Check the network connection and the credentials in Settings." });
        banners.Children.Add(new ComponentBanner { Kind = BannerKind.Failed, Title = "1 check could not run (DH-USR-003, LDAP timeout).", Detail = "Not a finding — the score may be lower than shown.", ActionContent = "View failed checks", ActionCommand = new RelayCommand(() => { }) });
        root.Children.Add(Row(Caption("Banner (info · warn · error · failed)", 11), banners));

        // StatusChip kinds
        var chips = new WrapPanel();
        foreach (var (kind, text) in new (Tone, string)[]
                 {
                     (Tone.Ok, "Enabled"), (Tone.Warn, "Expires in 9 days"), (Tone.Info, "Cached"), (Tone.Neutral, "Disabled"),
                     (Tone.Failed, "Check failed"), (Tone.NotApplicable, "n/a"),
                     (Tone.Critical, "Critical"), (Tone.High, "High"), (Tone.Medium, "Medium"), (Tone.Low, "Low"),
                 })
            chips.Children.Add(new StatusChip { Kind = kind, Text = text, Margin = new Thickness(0, 0, 8, 6) });
        root.Children.Add(Row(Caption("StatusChip (status · state · severity)", 11), chips));

        return Backdrop(root);
    }

    // Very long texts at the smallest supported width
    private static FrameworkElement BuildComponentLongText()
    {
        const string longTitle = "Domain controllers, read-only domain controllers and every FSMO role holder of contoso.local including the forest root";
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Header(longTitle,
            "Domain controllers of this domain, their FSMO roles and whether their operating system still receives security updates from Microsoft",
            "Data from the scan of 2026-12-06 09:14 — 17 domain controllers in 4 sites, 3 of them on an end-of-life operating system",
            "Export the complete inventory (CSV)"));

        panel.Children.Add(new ComponentBanner
        {
            Kind = BannerKind.Failed,
            Title = "3 checks could not run because the LDAP query against dc01.contoso.local timed out after 120 seconds — DH-USR-003, DH-CMP-007, DH-DOM-011",
            Detail = "These checks are not findings. The score may be lower than shown until a scan completes them; run the scan again when the domain controller answers.",
            ActionContent = "View failed checks", ActionCommand = new RelayCommand(() => { }),
        });

        var kpis = new UniformGrid { Rows = 1 };
        foreach (var (label, value, caption) in new[]
                 {
                     ("Domain controllers including read-only domain controllers in branch offices", "1,234,567", "in this domain and every child domain of the forest"),
                     ("Global catalogs", "17", "of 17 DCs"),
                     ("FSMO role holders", "2", "5 roles held"),
                     ("End-of-life operating system", "3", "no more security updates — prioritise the domain controllers"),
                 })
            kpis.Children.Add(new KpiTile { Label = label, Value = value, Caption = caption, Accent = Tone.High, Margin = new Thickness(0, 0, 12, 0) });
        panel.Children.Add(kpis);

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        line.Children.Add(new SearchBox { Width = 360, Placeholder = "Filter by name, operating system, FSMO role, site or distinguished name" });
        line.Children.Add(new StatusChip { Kind = Tone.Failed, Text = "Check failed — LDAP timeout after 120 seconds on dc01.contoso.local", MaxWidth = 220, Margin = new Thickness(12, 0, 0, 0) });
        panel.Children.Add(line);
        return Backdrop(panel);
    }

    private static PageHeader Header(string title, string subtitle, string meta, string export = "Export CSV")
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(new Button { Content = "↻  Refresh", Style = (Style)Res("PrimaryButton") });
        actions.Children.Add(new SplitButton
        {
            Content = export, Margin = new Thickness(8, 0, 0, 0), Command = new RelayCommand(() => { }),
            ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "CSV (all 5)" } } },
        });
        return new PageHeader { Title = title, Subtitle = subtitle, Meta = meta, Actions = actions };
    }

    // A ContextMenu cannot sit in a page, so the menu is opened for real (as a popup, through
    // SplitButton.OpenDropDown — which also applies DarkContextMenu) and captured into an image.
    private static FrameworkElement OpenMenuSnapshot()
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "CSV (2 filtered)" });
        menu.Items.Add(new MenuItem { Header = "CSV (all 5)" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Excel (2 filtered)" });
        menu.Items.Add(new MenuItem { Header = "Excel (all 5)", IsEnabled = false });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Visible columns only", IsCheckable = true, IsChecked = true });
        var split = new SplitButton { Content = "Export CSV", Command = new RelayCommand(() => { }), ContextMenu = menu };
        var host  = new Border { Child = split };
        Layout(host, 300, 40);
        if (!split.OpenDropDown()) throw new InvalidOperationException("menu did not open");
        try
        {
            Flush();
            menu.UpdateLayout();
            var highlighted = (MenuItem)menu.Items[1];
            highlighted.ApplyTemplate();
            Simulate(highlighted, MenuItem.IsHighlightedProperty);
            menu.UpdateLayout();
            Flush();
            int w = (int)Math.Ceiling(menu.ActualWidth), h = (int)Math.Ceiling(menu.ActualHeight);
            if (w < 10 || h < 10) throw new InvalidOperationException($"menu not laid out ({w}x{h})");
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(menu), null, new Rect(0, 0, w, h));
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return new System.Windows.Controls.Image { Source = bmp, Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left };
        }
        finally { menu.IsOpen = false; }
    }
}
