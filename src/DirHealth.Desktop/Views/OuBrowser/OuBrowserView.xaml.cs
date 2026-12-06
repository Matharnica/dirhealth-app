using System.Windows;
using System.Windows.Controls;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.OuBrowser;

public partial class OuBrowserView : UserControl
{
    public OuBrowserView() => InitializeComponent();

    // R5: a click in the tree selects the OU through the table (SelectOUAsync loads its counts)
    private void OuTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is OuBrowserViewModel vm) vm.SelectNode(e.NewValue as OuNode);
    }
}
