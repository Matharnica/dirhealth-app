using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Data;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.Findings;

public partial class FindingsView : UserControl
{
    private FindingsViewModel? _vm;
    private FindingListItem? _lastSelected;   // row to return to after "Back" / Esc
    // XAML values of the two columns, restored when the page gets wide again
    private readonly GridLength _cardWidth;
    private readonly double _cardMinWidth, _listMaxWidth;

    public FindingsView()
    {
        InitializeComponent();
        // R4: "Group by severity" — a CollectionViewSource keeps its group descriptions when the list
        // (FindingItems) is replaced, so the toggle only has to add or remove one description.
        // DataContextChanged fires on every navigation: unsubscribe the old VM first (no leak).
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm = DataContext as FindingsViewModel;
            if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
            ApplyGrouping();
        };
        // Every context menu in this view is dark, incl. the copy menu of the shared objects table.
        // An implicit ContextMenu style in Resources does not reach menus (they live outside the tree),
        // so the style is set on the menus themselves; menus with their own style keep it.
        Loaded             += (_, _) => DarkenContextMenus();
        ContextMenuOpening += (_, _) => DarkenContextMenus();

        // Polish P1: narrow page → list over the whole width, card over the list (handler on this view only)
        _cardWidth    = CardColumn.Width;
        _cardMinWidth = CardColumn.MinWidth;
        _listMaxWidth = ListColumn.MaxWidth;
        SizeChanged += (_, _) => ApplyWidthMode();
        ResponsiveLayout.FocusWhenShown(BackButton);
    }

    private void ApplyWidthMode()
    {
        if (ResponsiveLayout.UpdateNarrow(this))
        {
            CardColumn.Width    = new GridLength(0);
            CardColumn.MinWidth = 0;
            ListColumn.MaxWidth = double.PositiveInfinity;
        }
        else
        {
            CardColumn.Width    = _cardWidth;
            CardColumn.MinWidth = _cardMinWidth;
            ListColumn.MaxWidth = _listMaxWidth;
        }
    }

    private void DarkenContextMenus()
    {
        if (TryFindResource("DarkContextMenu") is not Style dark) return;
        var stack = new Stack<DependencyObject>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is FrameworkElement { ContextMenu: { } menu } && menu.ReadLocalValue(StyleProperty) == DependencyProperty.UnsetValue)
                menu.Style = dark;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FindingsViewModel.GroupBySeverity)) ApplyGrouping();
        if (e.PropertyName != nameof(FindingsViewModel.SelectedFinding) || _vm is null) return;
        if (_vm.SelectedFindingItem is { } item) { _lastSelected = item; return; }
        // Closed from inside the card ("Back", Esc in the card): the focus goes back to its row.
        // Not when the selection vanished while typing a filter — the focus stays in the search box.
        if (CardPanel.IsKeyboardFocusWithin) ResponsiveLayout.FocusItem(FindingsList, _lastSelected);
    }

    private void ApplyGrouping()
    {
        var source = (CollectionViewSource)Resources["FindingsSource"];
        var group  = _vm?.GroupBySeverity == true;
        if (group == (source.GroupDescriptions.Count > 0)) return;
        source.GroupDescriptions.Clear();
        if (group) source.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FindingListItem.SeverityText)));
    }
}
