using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Data;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.Findings;

public partial class FindingsView : UserControl
{
    private FindingsViewModel? _vm;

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
