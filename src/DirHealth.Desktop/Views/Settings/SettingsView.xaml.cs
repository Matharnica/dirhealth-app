using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.Settings;

public partial class SettingsView : UserControl
{
    private SettingsViewModel? _vm;

    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            // DataContextChanged fires on every navigation — drop the old subscription first
            if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm = DataContext as SettingsViewModel;
            if (_vm is null) return;
            _vm.PropertyChanged += OnVmPropertyChanged;

            if (!string.IsNullOrEmpty(_vm.Password))
                PasswordInput.Password = _vm.Password;
            ScrollToSection(_vm.SelectedSection);
        };
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SelectedSection) && sender is SettingsViewModel vm)
            ScrollToSection(vm.SelectedSection);
    }

    /// <summary>Section card of a SelectedSection value ("Connection", "Schedule", "Updates", "About").</summary>
    internal FrameworkElement? SectionElement(string? section) =>
        string.IsNullOrEmpty(section) ? null : FindName(section + "Section") as FrameworkElement;

    // R7: the former section navigation is gone; SelectedSection now brings its card into view
    private void ScrollToSection(string? section)
    {
        if (SectionElement(section) is not { } target) return;
        if (IsLoaded) target.BringIntoView();
        else
        {
            void OnLoaded(object s, RoutedEventArgs e) { Loaded -= OnLoaded; target.BringIntoView(); }
            Loaded += OnLoaded;
        }
    }

    private void PasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            vm.Password = PasswordInput.Password;
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }
}
