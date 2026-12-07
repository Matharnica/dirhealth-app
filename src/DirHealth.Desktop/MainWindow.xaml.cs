using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop;

public partial class MainWindow : Window
{
    /// <summary>Ctrl+K: keyboard focus into the title-bar search (R2).</summary>
    public static readonly RoutedUICommand FocusSearchCommand = new("Search AD", nameof(FocusSearchCommand), typeof(MainWindow));

    private readonly WindowStateStore _windowStateStore = new();

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        RestoreWindowState();

        StateChanged += (_, _) =>
        {
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
        };

        Closing += (_, _) => SaveWindowState();

        // H1: the active entry must never sit outside the visible part of the sidebar. After the
        // Tag bindings have switched (they react to CurrentViewName), scroll it into view.
        viewModel.PropertyChanged += OnViewModelPropertyChanged;

        Loaded += async (_, _) =>
        {
            if (viewModel.Dashboard.RunScanCommand.CanExecute(null))
                await viewModel.Dashboard.RunScanCommand.ExecuteAsync(null);
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentViewName))
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(BringActiveNavIntoView));
    }

    /// <summary>Scrolls the sidebar so the entry of the current page is fully visible.</summary>
    internal void BringActiveNavIntoView() => ActiveNavEntry()?.BringIntoView();

    /// <summary>The sidebar entry marked active (Tag = true), or null for pages without one.</summary>
    internal Button? ActiveNavEntry()
    {
        for (var i = 0; i < NavItems.Children.Count; i++)
            if (NavItems.Children[i] is Button { Tag: true } b) return b;
        return null;
    }

    /// <summary>Ctrl+K: focus the search box and select its text, so typing replaces the old term.</summary>
    internal void FocusGlobalSearch()
    {
        GlobalSearchBox.Focus();
        Keyboard.Focus(GlobalSearchBox);
        GlobalSearchBox.SelectAll();
    }

    private void FocusSearch_Executed(object sender, ExecutedRoutedEventArgs e) => FocusGlobalSearch();

    private void RestoreWindowState()
    {
        // backlog 2026-12-07: never larger than the work area (1366×768 at 125 % is only ≈1093×574)
        var workArea = SystemParameters.WorkArea;
        var state = WindowPlacement.Fit(_windowStateStore.Load(), workArea.Width, workArea.Height);

        Width  = state.Width;
        Height = state.Height;

        if (!double.IsNaN(state.Left) && !double.IsNaN(state.Top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = state.Left;
            Top  = state.Top;
        }

        if (state.Maximized)
            WindowState = WindowState.Maximized;
    }

    private void SaveWindowState()
    {
        var isMaximized = WindowState == WindowState.Maximized;
        _windowStateStore.Save(new WindowStateData
        {
            Left      = isMaximized ? RestoreBounds.Left   : Left,
            Top       = isMaximized ? RestoreBounds.Top    : Top,
            Width     = isMaximized ? RestoreBounds.Width  : Width,
            Height    = isMaximized ? RestoreBounds.Height : Height,
            Maximized = isMaximized
        });
    }

    private void TitleBar_Minimize(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void TitleBar_MaximizeRestore(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void TitleBar_Close(object sender, RoutedEventArgs e)
        => Close();
}
