using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.UserBrowser;

public partial class UserBrowserView : UserControl
{
    // Wide layout of the detail panel (XAML values) — restored when the page gets wide again
    private static readonly Thickness BesideMargin = new(8, 20, 24, 20);

    public UserBrowserView()
    {
        InitializeComponent();
        // Polish P1: width decides "detail beside the list" or "detail over the list". Both handlers sit
        // on elements of this view — nothing outside holds a reference, so no leak on navigation.
        SizeChanged     += (_, _) => ApplyWidthMode();
        ListBody.SizeChanged += (_, _) => ApplyWidthMode();   // the header height decides where the body starts
        UserTable.PreviewMouseLeftButtonUp += UserTable_MouseUp;
        ResponsiveLayout.FocusWhenShown(BackButton);
    }

    // Row selection opens the detail via TableViewModel.SelectionChanged (S14-1).

    private void ExportUsers_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not UserBrowserViewModel vm) return;
        var dlg = new UserExportDialog(vm.Table.FilteredCount, vm.Table.TotalCount)
        {
            Owner = Window.GetWindow(this),
        };
        if (dlg.ShowDialog() == true && dlg.Result is { } options)
            vm.ExportFullUsers(options);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && BackToList()) e.Handled = true;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => BackToList();

    /// <summary>
    /// Closes the detail and puts the focus back on its row. The selection stays (the row remains
    /// marked); a click on that row, Enter or a double-click opens the detail again.
    /// </summary>
    private bool BackToList()
    {
        if (DataContext is not UserBrowserViewModel vm || !vm.ShowDetail) return false;
        vm.ShowDetail = false;
        ResponsiveLayout.FocusItem(UserTable.FindName("TableGrid") as DataGrid, vm.Table.SelectedItem);
        return true;
    }

    // The selected row was clicked again after "Back" — no selection change, so open the detail here
    private void UserTable_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not UserBrowserViewModel { ShowDetail: false, Table.SelectedItem: { } selected } vm) return;
        if (UserTable.FindName("TableGrid") is DataGrid grid && ResponsiveLayout.RowUnder(grid, e) is { } row
            && ReferenceEquals(row.Item, selected))
            vm.ShowDetail = true;
    }

    // Narrow page: the detail column stays 0 and the panel covers the list body (below the page header,
    // inside the list padding 24/16/16). Wide page: the XAML layout (column 2, splitter, DetailColumn style).
    private void ApplyWidthMode()
    {
        if (ResponsiveLayout.UpdateNarrow(this))
        {
            DetailColumn.MinWidth = 0;
            DetailColumn.MaxWidth = 0;
            Grid.SetColumn(DetailPanel, 0);
            Grid.SetColumnSpan(DetailPanel, 3);
            var top = ListBody.TransformToAncestor(Root).Transform(new Point()).Y;
            var margin = new Thickness(24, top, 16, 16);
            if (DetailPanel.Margin != margin) DetailPanel.Margin = margin;
        }
        else
        {
            DetailColumn.ClearValue(ColumnDefinition.MinWidthProperty);
            DetailColumn.ClearValue(ColumnDefinition.MaxWidthProperty);
            Grid.SetColumn(DetailPanel, 2);
            Grid.SetColumnSpan(DetailPanel, 1);
            if (DetailPanel.Margin != BesideMargin) DetailPanel.Margin = BesideMargin;
        }
    }
}
