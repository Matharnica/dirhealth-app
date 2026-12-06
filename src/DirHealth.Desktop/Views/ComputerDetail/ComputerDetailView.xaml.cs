using System.Windows.Controls;

namespace DirHealth.Desktop.Views.ComputerDetail;

public partial class ComputerDetailView : UserControl
{
    public ComputerDetailView()
    {
        InitializeComponent();
        // R6: every context menu in this view is dark (incl. the DataTable copy menu)
        DirHealth.Desktop.Views.AdSearch.DarkContextMenus.Attach(this);
    }
}
