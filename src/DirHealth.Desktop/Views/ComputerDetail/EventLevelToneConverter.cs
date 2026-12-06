using System.Globalization;
using System.Windows.Data;
using DirHealth.Desktop.Components;

namespace DirHealth.Desktop.Views.ComputerDetail;

/// <summary>
/// Event log level (Win32_NTLogEvent.Type) → chip colour (R6, design review M13): errors and failed
/// audits red, warnings amber, information blue, successful audits green, anything else neutral.
/// The chip always shows the level as text too — colour is never the only signal.
/// </summary>
public sealed class EventLevelToneConverter : IValueConverter
{
    public static Tone For(string? level) => level?.Trim().ToLowerInvariant() switch
    {
        "error" or "audit failure" => Tone.Critical,
        "warning"                  => Tone.Warn,
        "information"              => Tone.Info,
        "audit success"            => Tone.Ok,
        _                          => Tone.Neutral,
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => For(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
