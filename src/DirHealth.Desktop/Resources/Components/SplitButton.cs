using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Split button (R1b, design review §3.4 "Export-Split-Button"): the left part runs
/// <see cref="Command"/> (the most common action, e.g. CSV of the filtered rows), the arrow on the
/// right opens the control's <see cref="FrameworkElement.ContextMenu"/> with all variants. Both parts
/// are separate buttons — a disabled primary action (no filtered rows) does not lock the menu.
/// Keyboard: Tab reaches both parts, Enter/Space on the left part runs the action, Enter/Space on the
/// arrow, Alt+Down or F4 anywhere on the control open the menu (arrow keys move, Esc closes).
/// The menu gets the dark "DarkContextMenu" style unless it has its own. Look: SplitButton.xaml.
/// </summary>
[TemplatePart(Name = "PART_Primary",  Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_DropDown", Type = typeof(ButtonBase))]
public class SplitButton : ContentControl
{
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(SplitButton), new PropertyMetadata(null));
    public static readonly DependencyProperty CommandParameterProperty =
        DependencyProperty.Register(nameof(CommandParameter), typeof(object), typeof(SplitButton), new PropertyMetadata(null));
    public static readonly DependencyProperty DropDownLabelProperty =
        DependencyProperty.Register(nameof(DropDownLabel), typeof(string), typeof(SplitButton), new PropertyMetadata("More options"));

    /// <summary>Action of the left part.</summary>
    public ICommand? Command          { get => (ICommand?)GetValue(CommandProperty);  set => SetValue(CommandProperty, value); }
    public object?   CommandParameter { get => GetValue(CommandParameterProperty);    set => SetValue(CommandParameterProperty, value); }
    /// <summary>Accessible name and tooltip of the arrow part ("More export formats").</summary>
    public string    DropDownLabel    { get => (string)GetValue(DropDownLabelProperty); set => SetValue(DropDownLabelProperty, value); }

    private ButtonBase? _primary, _dropDown;

    static SplitButton() => FocusableProperty.OverrideMetadata(typeof(SplitButton), new FrameworkPropertyMetadata(false));

    public override void OnApplyTemplate()
    {
        if (_dropDown is not null) _dropDown.Click -= DropDown_Click;
        base.OnApplyTemplate();
        _primary  = GetTemplateChild("PART_Primary")  as ButtonBase;
        _dropDown = GetTemplateChild("PART_DropDown") as ButtonBase;
        if (_dropDown is not null) _dropDown.Click += DropDown_Click;
        NameParts();
    }

    // The left part is what a screen reader lands on: it carries the control's name
    private void NameParts()
    {
        if (Content is string s) AutomationProperties.SetName(this, s);
        if (_primary is not null) AutomationProperties.SetName(_primary, AutomationProperties.GetName(this));
    }

    private void DropDown_Click(object sender, RoutedEventArgs e) => OpenDropDown();

    /// <summary>Opens the menu below the control. False when there is no menu.</summary>
    public bool OpenDropDown()
    {
        if (ContextMenu is not { } menu) return false;
        if (menu.ReadLocalValue(StyleProperty) == DependencyProperty.UnsetValue && TryFindResource("DarkContextMenu") is Style dark)
            menu.Style = dark;
        // The menu lives outside the visual tree: hand it this control's DataContext explicitly, so
        // its item bindings (labels, commands) resolve the first time it opens.
        if (menu.ReadLocalValue(DataContextProperty) == DependencyProperty.UnsetValue)
            menu.SetBinding(DataContextProperty, new System.Windows.Data.Binding(nameof(DataContext)) { Source = this });
        menu.PlacementTarget = this;
        menu.Placement       = PlacementMode.Bottom;
        menu.IsOpen          = true;
        return true;
    }

    /// <summary>True for the keys that open the menu: Alt+Down (arrives as Key.System) and F4.</summary>
    internal static bool IsOpenKey(Key key, Key systemKey) =>
        key == Key.F4 || (key == Key.System && systemKey == Key.Down);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && IsOpenKey(e.Key, e.SystemKey) && OpenDropDown()) e.Handled = true;
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        NameParts();
    }
}
