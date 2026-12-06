using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DirHealth.Desktop.Components;

/// <summary>
/// One key figure (R1b, design review §3.4): label (overline, shown in capitals), big value, optional
/// caption and an accent stripe on the left (<see cref="Accent"/>: a severity or a status).
/// <see cref="IsUnavailable"/> = the figure could not be determined (query/check failed): value "—",
/// stripe and caption in state.failed (violet) — never the Critical red, never a plain 0.
/// Not clickable (yet). Look: Resources/Components/KpiTile.xaml.
/// </summary>
[TemplatePart(Name = "PART_Stripe",  Type = typeof(Border))]
[TemplatePart(Name = "PART_Label",   Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_Value",   Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_Caption", Type = typeof(TextBlock))]
public class KpiTile : Control
{
    public static readonly DependencyProperty LabelProperty         = Reg(nameof(Label),   typeof(string), "");
    public static readonly DependencyProperty ValueProperty         = Reg(nameof(Value),   typeof(string), "");
    public static readonly DependencyProperty CaptionProperty       = Reg(nameof(Caption), typeof(string), "");
    public static readonly DependencyProperty AccentProperty        = Reg(nameof(Accent),  typeof(Tone),   Tone.Neutral);
    public static readonly DependencyProperty IsUnavailableProperty = Reg(nameof(IsUnavailable), typeof(bool), false);
    public static readonly DependencyProperty UnavailableTextProperty = Reg(nameof(UnavailableText), typeof(string), "Not available");

    /// <summary>What the figure counts, in normal case ("Global catalogs"); rendered in capitals.</summary>
    public string Label   { get => (string)GetValue(LabelProperty);   set => SetValue(LabelProperty, value); }
    /// <summary>The figure. Bind numbers directly — the binding turns them into text.</summary>
    public string Value   { get => (string)GetValue(ValueProperty);   set => SetValue(ValueProperty, value); }
    /// <summary>Optional line below the figure ("of 5 DCs"); wraps.</summary>
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    /// <summary>Colour of the left stripe; Neutral = no stripe.</summary>
    public Tone   Accent  { get => (Tone)GetValue(AccentProperty);    set => SetValue(AccentProperty, value); }
    /// <summary>The figure could not be determined (failed query/check).</summary>
    public bool   IsUnavailable { get => (bool)GetValue(IsUnavailableProperty); set => SetValue(IsUnavailableProperty, value); }
    /// <summary>Caption while unavailable when <see cref="Caption"/> is empty.</summary>
    public string UnavailableText { get => (string)GetValue(UnavailableTextProperty); set => SetValue(UnavailableTextProperty, value); }

    private Border? _stripe;
    private TextBlock? _label, _value, _caption;

    static KpiTile() => FocusableProperty.OverrideMetadata(typeof(KpiTile), new FrameworkPropertyMetadata(false));

    private static DependencyProperty Reg(string name, Type type, object def) =>
        DependencyProperty.Register(name, type, typeof(KpiTile), new PropertyMetadata(def, (d, _) => ((KpiTile)d).Update()));

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _stripe  = GetTemplateChild("PART_Stripe")  as Border;
        _label   = GetTemplateChild("PART_Label")   as TextBlock;
        _value   = GetTemplateChild("PART_Value")   as TextBlock;
        _caption = GetTemplateChild("PART_Caption") as TextBlock;
        Update();
    }

    /// <summary>Text a screen reader announces, e.g. "Global catalogs: 3, of 5 DCs".</summary>
    internal string SpokenText
    {
        get
        {
            var value   = IsUnavailable ? UnavailableText : Value;
            var caption = IsUnavailable && string.IsNullOrEmpty(Caption) ? "" : Caption;
            return string.IsNullOrEmpty(caption) ? $"{Label}: {value}" : $"{Label}: {value}, {caption}";
        }
    }

    private void Update()
    {
        AutomationProperties.SetName(this, SpokenText);
        if (_value is null) return;   // before the template is applied

        _label!.Text = (Label ?? "").ToUpperInvariant();
        _label.ToolTip = string.IsNullOrEmpty(Label) ? null : Label;

        _value.Text    = IsUnavailable ? "—" : Value;
        _value.ToolTip = IsUnavailable ? UnavailableText : Value;
        _value.SetResourceReference(TextBlock.ForegroundProperty, IsUnavailable ? "StateFailedBrush" : "TextPrimaryBrush");

        var caption = IsUnavailable && string.IsNullOrEmpty(Caption) ? UnavailableText : Caption;
        _caption!.Text       = caption;
        _caption.Visibility  = string.IsNullOrEmpty(caption) ? Visibility.Collapsed : Visibility.Visible;
        _caption.SetResourceReference(TextBlock.ForegroundProperty, IsUnavailable ? "StateFailedBrush" : "TextSecondaryBrush");

        var tone = IsUnavailable ? Tone.Failed : Accent;
        _stripe!.Visibility = tone == Tone.Neutral ? Visibility.Collapsed : Visibility.Visible;
        _stripe.SetResourceReference(Border.BackgroundProperty, ToneResources.For(tone).Accent);
    }
}
