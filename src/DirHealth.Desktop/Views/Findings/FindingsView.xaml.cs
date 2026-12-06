using System.ComponentModel;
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
