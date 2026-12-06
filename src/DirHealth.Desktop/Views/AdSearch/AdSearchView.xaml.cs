using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.AdSearch;

public partial class AdSearchView : UserControl
{
    public AdSearchView()
    {
        InitializeComponent();
        // R6: every context menu in this view is dark (incl. the DataTable copy menu)
        DirHealth.Desktop.Views.AdSearch.DarkContextMenus.Attach(this);
        // Polish P1: narrow page → the detail lies over the results (handler on this view only, no leak)
        SizeChanged += (_, _) => ApplyWidthMode();
        ResponsiveLayout.FocusWhenShown(BackButton);
    }

    // Double-click / Enter on a result → TableViewModel.Activated → OpenDetailAsync (S15-2).

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && BackToResults()) e.Handled = true;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => BackToResults();

    /// <summary>Closes the detail (✕, "Back", Esc) and puts the focus back on the result row.</summary>
    private bool BackToResults()
    {
        if (DataContext is not AdSearchViewModel vm || !vm.ShowDetail) return false;
        vm.CloseDetail();
        ResponsiveLayout.FocusItem(ResultsTable.FindName("TableGrid") as DataGrid, vm.Table.SelectedItem);
        return true;
    }

    // Narrow page: the detail column is 0 and the panel (style DetailPanelStyle) spans the results column
    private void ApplyWidthMode()
    {
        var width = ResponsiveLayout.UpdateNarrow(this) ? new GridLength(0) : GridLength.Auto;
        if (SearchDetailColumn.Width != width) SearchDetailColumn.Width = width;
    }
}
