using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace DirHealth.Desktop.Components;

/// <summary>
/// Message bar above a page's content (R1b, design review §3.4): <see cref="Kind"/> info · warn ·
/// error · failed, each with its own banner tokens (not the severity tints, so "the scan could not
/// reach the DC" never looks like a Critical finding). Title, detail and an optional action button;
/// all text wraps. Look: Resources/Components/Banner.xaml.
/// </summary>
[TemplatePart(Name = "PART_Root", Type = typeof(Border))]
[TemplatePart(Name = "PART_Bar",  Type = typeof(Border))]
[TemplatePart(Name = "PART_Icon", Type = typeof(TextBlock))]
public class Banner : Control
{
    public static readonly DependencyProperty KindProperty   = Reg(nameof(Kind),   typeof(BannerKind), BannerKind.Info);
    public static readonly DependencyProperty TitleProperty  = Reg(nameof(Title),  typeof(string), "");
    public static readonly DependencyProperty DetailProperty = Reg(nameof(Detail), typeof(string), "");
    public static readonly DependencyProperty ActionContentProperty =
        DependencyProperty.Register(nameof(ActionContent), typeof(object), typeof(Banner), new PropertyMetadata(null));
    public static readonly DependencyProperty ActionCommandProperty =
        DependencyProperty.Register(nameof(ActionCommand), typeof(ICommand), typeof(Banner), new PropertyMetadata(null));

    public BannerKind Kind   { get => (BannerKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>One sentence: what happened.</summary>
    public string     Title  { get => (string)GetValue(TitleProperty);    set => SetValue(TitleProperty, value); }
    /// <summary>Optional: why, and what it means for the results; hidden when empty.</summary>
    public string     Detail { get => (string)GetValue(DetailProperty);   set => SetValue(DetailProperty, value); }
    /// <summary>Label of the optional action button ("View failed checks"); no button when null.</summary>
    public object?    ActionContent { get => GetValue(ActionContentProperty); set => SetValue(ActionContentProperty, value); }
    public ICommand?  ActionCommand { get => (ICommand?)GetValue(ActionCommandProperty); set => SetValue(ActionCommandProperty, value); }

    private Border? _root, _bar;
    private TextBlock? _icon;

    static Banner() => FocusableProperty.OverrideMetadata(typeof(Banner), new FrameworkPropertyMetadata(false));

    public Banner() => AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);

    private static DependencyProperty Reg(string name, Type type, object def) =>
        DependencyProperty.Register(name, type, typeof(Banner), new PropertyMetadata(def, (d, _) => ((Banner)d).Update()));

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _root = GetTemplateChild("PART_Root") as Border;
        _bar  = GetTemplateChild("PART_Bar")  as Border;
        _icon = GetTemplateChild("PART_Icon") as TextBlock;
        Update();
    }

    /// <summary>Word a screen reader announces before the title.</summary>
    internal static string KindWord(BannerKind kind) => kind switch
    {
        BannerKind.Warn   => "Warning",
        BannerKind.Error  => "Error",
        BannerKind.Failed => "Check failed",
        _                 => "Information",
    };

    // Symbol next to the colour, so the kind does not rest on colour alone (WCAG 1.4.1)
    internal static string Glyph(BannerKind kind) => kind switch
    {
        BannerKind.Warn   => "!",
        BannerKind.Error  => "✕",
        BannerKind.Failed => "⊘",
        _                 => "i",
    };

    private void Update()
    {
        AutomationProperties.SetName(this, string.IsNullOrEmpty(Detail)
            ? $"{KindWord(Kind)}: {Title}" : $"{KindWord(Kind)}: {Title}. {Detail}");
        if (_root is null) return;
        var (accent, background) = ToneResources.For(Kind);
        _root.SetResourceReference(Border.BackgroundProperty, background);
        _bar!.SetResourceReference(Border.BackgroundProperty, accent);
        _icon!.Text = Glyph(Kind);
        _icon.SetResourceReference(TextBlock.ForegroundProperty, accent);
    }
}
