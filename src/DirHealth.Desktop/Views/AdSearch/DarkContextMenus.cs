using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DirHealth.Desktop.Views.AdSearch;

/// <summary>
/// Gives every context menu below a view the dark "DarkContextMenu" style (R6), incl. the copy menu
/// the shared DataTable builds in code. An implicit ContextMenu style does not reach menus (they live
/// outside the visual tree), so the style is set on the menus themselves; menus with their own style
/// keep it. Same approach as FindingsView (R4). Used by the search, the user and the computer detail.
/// </summary>
internal static class DarkContextMenus
{
    /// <summary>Darkens the menus now and whenever one is about to open (rows are created lazily).</summary>
    public static void Attach(FrameworkElement view)
    {
        view.Loaded             += (_, _) => Apply(view);
        view.ContextMenuOpening += (_, _) => Apply(view);
    }

    public static void Apply(FrameworkElement view)
    {
        if (view.TryFindResource("DarkContextMenu") is not Style dark) return;
        var stack = new Stack<DependencyObject>();
        stack.Push(view);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is FrameworkElement { ContextMenu: { } menu } && menu.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue)
                menu.Style = dark;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }
}
