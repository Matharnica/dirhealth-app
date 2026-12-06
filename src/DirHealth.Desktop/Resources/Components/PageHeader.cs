using System.Windows;
using System.Windows.Controls;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Page header of a view (R1b, design review §3.4): title, optional subtitle and data state on the
/// left, actions (buttons, split button) on the right. Title and texts wrap — at 1100 px the actions
/// keep their size and the text column gives way. Look: Resources/Components/PageHeader.xaml.
/// </summary>
public class PageHeader : Control
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata("", OnTitleChanged));
    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty MetaProperty =
        DependencyProperty.Register(nameof(Meta), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty ActionsProperty =
        DependencyProperty.Register(nameof(Actions), typeof(object), typeof(PageHeader), new PropertyMetadata(null));

    /// <summary>Page title (type step "title").</summary>
    public string Title    { get => (string)GetValue(TitleProperty);    set => SetValue(TitleProperty, value); }
    /// <summary>One line on what the page shows; hidden when empty.</summary>
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    /// <summary>Data state / last load result (e.g. "5 domain controllers found"); hidden when empty.</summary>
    public string Meta     { get => (string)GetValue(MetaProperty);     set => SetValue(MetaProperty, value); }
    /// <summary>Content on the right, usually a horizontal StackPanel of buttons.</summary>
    public object? Actions { get => GetValue(ActionsProperty);          set => SetValue(ActionsProperty, value); }

    static PageHeader() => FocusableProperty.OverrideMetadata(typeof(PageHeader), new FrameworkPropertyMetadata(false));

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        System.Windows.Automation.AutomationProperties.SetName(d, e.NewValue as string ?? "");
}
