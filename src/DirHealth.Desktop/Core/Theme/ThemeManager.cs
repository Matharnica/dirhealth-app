using System.Windows;

namespace DirHealth.Desktop.Core.Theme;

/// <summary>
/// Dark only (Light is parked until after v3.0.0). Resource contract (R1a): App.xaml merges
/// Tokens → theme → Styles → Strings → Icons. <see cref="Apply"/> replaces the theme dictionary
/// at its own index instead of removing it and appending a new one at the end — appended last it
/// would sit behind Styles.xaml, and the order the styles were written against would no longer hold.
/// Theme brushes are referenced with DynamicResource, so a replaced dictionary reaches every element.
/// </summary>
public static class ThemeManager
{
    public static string CurrentTheme => "dark";

    // Assembly-qualified, so it resolves the same in the app and in the test host
    internal static readonly Uri DarkUri =
        new("pack://application:,,,/DirHealth;component/Resources/Themes/Dark.xaml", UriKind.Absolute);

    public static void LoadSavedTheme() => Apply("dark");

    public static void Apply(string _)
    {
        var dicts = Application.Current.Resources.MergedDictionaries;
        var theme = new ResourceDictionary { Source = DarkUri };

        var index = IndexOf(dicts, "/Themes/");
        if (index >= 0)
        {
            dicts[index] = theme;
            return;
        }
        // No theme yet: it belongs directly before the styles that consume it
        var styles = IndexOf(dicts, "/Styles.xaml");
        if (styles >= 0) dicts.Insert(styles, theme);
        else dicts.Add(theme);
    }

    internal static int IndexOf(IList<ResourceDictionary> dicts, string sourcePart)
    {
        for (var i = 0; i < dicts.Count; i++)
            if (dicts[i].Source?.OriginalString.Contains(sourcePart, StringComparison.OrdinalIgnoreCase) == true)
                return i;
        return -1;
    }
}
