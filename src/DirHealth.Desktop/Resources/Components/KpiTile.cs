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
/// Polish P1: <see cref="IsCompactLayout"/> = one line "value LABEL", smaller figure, caption only as
/// tooltip — when <see cref="IsCompact"/> is set, or automatically in a low window
/// (<see cref="ResponsiveLayout.IsShortProperty"/>, inherited from the window root).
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
    public static readonly DependencyProperty IsCompactProperty     = Reg(nameof(IsCompact), typeof(bool), false);

    /// <summary>The window is low (inherited from <see cref="ResponsiveLayout.TrackHeightProperty"/> on the window root).</summary>
    public static readonly DependencyProperty IsShortProperty = ResponsiveLayout.IsShortProperty.AddOwner(typeof(KpiTile),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, (d, _) => ((KpiTile)d).Update()));

    private static readonly DependencyPropertyKey IsCompactLayoutKey = DependencyProperty.RegisterReadOnly(
        nameof(IsCompactLayout), typeof(bool), typeof(KpiTile), new PropertyMetadata(false));
    /// <summary>Effective form: <see cref="IsCompact"/> or a low window. The style switches the template on it.</summary>
    public static readonly DependencyProperty IsCompactLayoutProperty = IsCompactLayoutKey.DependencyProperty;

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
    /// <summary>Always one line (value + label), regardless of the window height.</summary>
    public bool   IsCompact { get => (bool)GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }
    public bool   IsCompactLayout => (bool)GetValue(IsCompactLayoutProperty);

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
        // switches the template (style trigger) → OnApplyTemplate → Update again with the new parts
        var compact = IsCompact || (bool)GetValue(IsShortProperty);
        if (IsCompactLayout != compact) SetValue(IsCompactLayoutKey, compact);
        if (_value is null) return;   // before the template is applied

        var caption = IsUnavailable && string.IsNullOrEmpty(Caption) ? UnavailableText : Caption;
        // compact: the caption is not drawn — it stays reachable as tooltip (and in the spoken name)
        var hidden  = compact && !string.IsNullOrEmpty(caption) ? $" — {caption}" : "";

        _label!.Text = (Label ?? "").ToUpperInvariant();
        _label.ToolTip = string.IsNullOrEmpty(Label) ? null : Label + hidden;

        _value.Text    = IsUnavailable ? "—" : Value;
        _value.ToolTip = (IsUnavailable ? UnavailableText : Value) + hidden;
        _value.SetResourceReference(TextBlock.ForegroundProperty, IsUnavailable ? "StateFailedBrush" : "TextPrimaryBrush");

        _caption!.Text       = caption;
        _caption.Visibility  = compact || string.IsNullOrEmpty(caption) ? Visibility.Collapsed : Visibility.Visible;
        _caption.SetResourceReference(TextBlock.ForegroundProperty, IsUnavailable ? "StateFailedBrush" : "TextSecondaryBrush");

        var tone = IsUnavailable ? Tone.Failed : Accent;
        _stripe!.Visibility = tone == Tone.Neutral ? Visibility.Collapsed : Visibility.Visible;
        _stripe.SetResourceReference(Border.BackgroundProperty, ToneResources.For(tone).Accent);
    }
}
