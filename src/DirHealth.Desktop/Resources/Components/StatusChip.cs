using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Small chip for table cells and detail rows (R1b, design review §3.4): always text plus colour,
/// never colour alone. <see cref="Kind"/> picks the token pair — status (Ok/Warn/Info/Neutral), check
/// state (Failed/NotApplicable) or a severity (badge pair from SeverityPalette). Every pair has
/// ≥ 4.5:1 contrast (ComponentsTests). Long text trims with a tooltip. Look: StatusChip.xaml.
/// </summary>
[TemplatePart(Name = "PART_Root", Type = typeof(Border))]
[TemplatePart(Name = "PART_Text", Type = typeof(TextBlock))]
public class StatusChip : Control
{
    public static readonly DependencyProperty TextProperty = Reg(nameof(Text), typeof(string), "");
    public static readonly DependencyProperty KindProperty = Reg(nameof(Kind), typeof(Tone), Tone.Neutral);

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Tone   Kind { get => (Tone)GetValue(KindProperty);   set => SetValue(KindProperty, value); }

    private Border? _root;
    private TextBlock? _text;

    static StatusChip() => FocusableProperty.OverrideMetadata(typeof(StatusChip), new FrameworkPropertyMetadata(false));

    private static DependencyProperty Reg(string name, Type type, object def) =>
        DependencyProperty.Register(name, type, typeof(StatusChip), new PropertyMetadata(def, (d, _) => ((StatusChip)d).Update()));

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _root = GetTemplateChild("PART_Root") as Border;
        _text = GetTemplateChild("PART_Text") as TextBlock;
        Update();
    }

    private void Update()
    {
        AutomationProperties.SetName(this, Text ?? "");
        if (_root is null) return;
        var (text, background, _) = ToneResources.For(Kind);
        _root.SetResourceReference(Border.BackgroundProperty, background);
        _text!.SetResourceReference(TextBlock.ForegroundProperty, text);
        _text.Text    = Text;
        _text.ToolTip = string.IsNullOrEmpty(Text) ? null : Text;
    }
}
