using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Search / filter input (R1b, design review §3.4): a TextBox with a search icon, a placeholder that
/// shows while it is empty, and a clear button that shows while it is not. Esc clears the text (and
/// is passed on when the box is already empty, so a dialog can still close with Esc). Bind Text with
/// UpdateSourceTrigger=PropertyChanged for a live filter. Look: Resources/Components/SearchBox.xaml.
/// </summary>
[TemplatePart(Name = "PART_Clear", Type = typeof(ButtonBase))]
public class SearchBox : TextBox
{
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(SearchBox),
            new PropertyMetadata("Search", (d, e) => AutomationProperties.SetName(d, e.NewValue as string ?? "")));

    /// <summary>Shown while empty; also the accessible name of the box.</summary>
    public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }

    private ButtonBase? _clear;

    public SearchBox() => AutomationProperties.SetName(this, Placeholder);

    public override void OnApplyTemplate()
    {
        if (_clear is not null) _clear.Click -= Clear_Click;
        base.OnApplyTemplate();
        _clear = GetTemplateChild("PART_Clear") as ButtonBase;
        if (_clear is not null) _clear.Click += Clear_Click;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Clear();
        Focus();
    }

    /// <summary>Handles Esc: clears a non-empty box. Returns whether the key was consumed.</summary>
    internal bool HandleKey(Key key)
    {
        if (key != Key.Escape || string.IsNullOrEmpty(Text)) return false;
        Clear();
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (HandleKey(e.Key)) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }
}
