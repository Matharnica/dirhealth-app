using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Polish P1 (design re-review 2026-12-06, §4 and top 5 #1): the window may be as small as 960×560 —
/// 1366×768 at 125 % or 1920×1080 at 150 % leave no more. Instead of a general responsive framework,
/// two flags with fixed thresholds:
/// <list type="bullet">
/// <item><see cref="IsNarrowProperty"/> — a list/detail page is narrower than <see cref="OverlayBelowWidth"/>:
/// the detail opens over the list (with "← Back") instead of as a second column. Each page sets it on
/// itself from its own width (SizeChanged in code-behind) and the flag inherits to its elements.</item>
/// <item><see cref="IsShortProperty"/> — the window is lower than <see cref="CompactBelowHeight"/>: KPI
/// tiles switch to their one-line form (<see cref="KpiTile.IsCompactLayout"/>). Set once on the window's
/// root through <see cref="TrackHeightProperty"/>; inherits to every page.</item>
/// </list>
/// What it does NOT do: change any view model state, or react to DPI (WPF already works in logical pixels).
/// </summary>
public static class ResponsiveLayout
{
    /// <summary>
    /// Width of the page (not of the window) below which the detail opens over the list. Page width =
    /// window − sidebar 210 − content margins 48, so 950 ≈ a 1210 px window: 1100×700 and 1093×574 get the
    /// overlay, 1280×800 keeps list and detail side by side (list ≥ 340 + splitter 8 + detail ≥ 472 = 820).
    /// </summary>
    public const double OverlayBelowWidth = 950;

    /// <summary>Window height below which KPI tiles turn compact (design re-review NM6: "below ~760").</summary>
    public const double CompactBelowHeight = 760;

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.RegisterAttached(
        "IsNarrow", typeof(bool), typeof(ResponsiveLayout),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetIsNarrow(DependencyObject d) => (bool)d.GetValue(IsNarrowProperty);
    public static void SetIsNarrow(DependencyObject d, bool value) => d.SetValue(IsNarrowProperty, value);

    public static readonly DependencyProperty IsShortProperty = DependencyProperty.RegisterAttached(
        "IsShort", typeof(bool), typeof(ResponsiveLayout),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetIsShort(DependencyObject d) => (bool)d.GetValue(IsShortProperty);
    public static void SetIsShort(DependencyObject d, bool value) => d.SetValue(IsShortProperty, value);

    /// <summary>On the window's root element: keep <see cref="IsShortProperty"/> in step with its height.</summary>
    public static readonly DependencyProperty TrackHeightProperty = DependencyProperty.RegisterAttached(
        "TrackHeight", typeof(bool), typeof(ResponsiveLayout), new PropertyMetadata(false, OnTrackHeightChanged));

    public static bool GetTrackHeight(DependencyObject d) => (bool)d.GetValue(TrackHeightProperty);
    public static void SetTrackHeight(DependencyObject d, bool value) => d.SetValue(TrackHeightProperty, value);

    /// <summary>A page of this width shows its detail over the list. 0 = not laid out yet → side by side.</summary>
    public static bool IsOverlayWidth(double pageWidth) => pageWidth > 0 && pageWidth < OverlayBelowWidth;

    /// <summary>A window of this height shows compact KPI tiles. 0 = not laid out yet → normal tiles.</summary>
    public static bool IsCompactHeight(double windowHeight) => windowHeight > 0 && windowHeight < CompactBelowHeight;

    /// <summary>Sets <see cref="IsNarrowProperty"/> on the page from its width; true = overlay mode.</summary>
    public static bool UpdateNarrow(FrameworkElement page)
    {
        var narrow = IsOverlayWidth(page.ActualWidth);
        if (GetIsNarrow(page) != narrow) SetIsNarrow(page, narrow);
        return narrow;
    }

    /// <summary>
    /// After "Back": scrolls the row of <paramref name="item"/> into view and gives it the keyboard focus
    /// (DataGrid: its first visible cell, so the arrow keys go on from there; ListBox: the item). Runs
    /// once the list is visible again (dispatcher, Loaded priority). Nothing happens without an item.
    /// </summary>
    public static void FocusItem(ItemsControl? list, object? item)
    {
        if (list is null || item is null) return;
        list.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!list.Items.Contains(item)) return;   // filtered away meanwhile
            switch (list)
            {
                case DataGrid grid:
                    grid.ScrollIntoView(item);
                    grid.UpdateLayout();
                    var column = grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).FirstOrDefault();
                    if (column is not null)
                    {
                        grid.CurrentCell = new DataGridCellInfo(item, column);
                        if (column.GetCellContent(item)?.Parent is DataGridCell cell && cell.Focus()) return;
                    }
                    (grid.ItemContainerGenerator.ContainerFromItem(item) as UIElement ?? grid).Focus();
                    break;
                case ListBox box:
                    box.ScrollIntoView(item);
                    box.UpdateLayout();
                    (box.ItemContainerGenerator.ContainerFromItem(item) as UIElement ?? box).Focus();
                    break;
                default:
                    list.Focus();
                    break;
            }
        }));
    }

    /// <summary>
    /// The "Back" button takes the keyboard focus whenever it appears: the list under the detail turns
    /// Hidden and would take the focus with it — then Esc (handled by the page) would no longer reach
    /// the page. The handler sits on the button itself (no leak).
    /// </summary>
    public static void FocusWhenShown(UIElement backButton) =>
        backButton.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
                backButton.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => backButton.Focus()));
        };

    /// <summary>The DataGrid row under a mouse event's source, or null (header, empty area).</summary>
    public static DataGridRow? RowUnder(DataGrid grid, MouseButtonEventArgs e) =>
        e.OriginalSource is DependencyObject source ? ItemsControl.ContainerFromElement(grid, source) as DataGridRow : null;

    private static void OnTrackHeightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement root) return;
        // the handler sits on the element itself — no outside reference, nothing to leak
        root.SizeChanged -= OnRootSizeChanged;
        if (e.NewValue is true)
        {
            root.SizeChanged += OnRootSizeChanged;
            UpdateShort(root);
        }
    }

    private static void OnRootSizeChanged(object sender, SizeChangedEventArgs e) => UpdateShort((FrameworkElement)sender);

    private static void UpdateShort(FrameworkElement root)
    {
        var isShort = IsCompactHeight(root.ActualHeight);
        if (GetIsShort(root) != isShort) SetIsShort(root, isShort);
    }
}
