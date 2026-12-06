using System.Windows.Controls;

namespace DirHealth.Desktop.Views.UserDetail;

public partial class UserDetailView : UserControl
{
    public UserDetailView()
    {
        InitializeComponent();
        // R6: every context menu in this view is dark (incl. the DataTable copy menu)
        DirHealth.Desktop.Views.AdSearch.DarkContextMenus.Attach(this);
    }
}
