using System.Globalization;
using System.Windows.Data;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Models;

namespace DirHealth.Desktop.Views.ComputerDetail;

/// <summary>
/// Event log level → chip colour (R6, design review M13): errors and failed audits red, warnings amber,
/// information blue, successful audits green, anything else neutral. The chip always shows the level as
/// text too — colour is never the only signal.
/// Backlog 2026-12-07: the colour comes from the numeric Win32_NTLogEvent.EventType, which is the same in
/// every Windows language — the Type text is localized ("Fehler", "Warnung" on a German server). The text
/// is only the fallback for entries without an EventType (0), and it knows the English and German names.
/// </summary>
public sealed class EventLevelToneConverter : IValueConverter
{
    /// <summary>The row: numeric EventType first, the level text only when the type is unknown.</summary>
    public static Tone For(WmiEventLogEntry? entry) => entry is null ? Tone.Neutral : For(entry.EventType, entry.Level);

    /// <summary>Win32_NTLogEvent.EventType: 1 Error, 2 Warning, 3 Information, 4 Audit Success, 5 Audit Failure.</summary>
    public static Tone For(int eventType, string? level) => eventType switch
    {
        1 or 5 => Tone.Critical,
        2      => Tone.Warn,
        3      => Tone.Info,
        4      => Tone.Ok,
        _      => For(level),
    };

    /// <summary>Text fallback: the English and German level names Win32_NTLogEvent.Type reports.</summary>
    public static Tone For(string? level) => level?.Trim().ToLowerInvariant() switch
    {
        "error" or "fehler"
            or "audit failure" or "security audit failure"
            or "überwachung gescheitert" or "überwachungsfehler" => Tone.Critical,
        "warning" or "warnung"                                => Tone.Warn,
        "information" or "informationen" or "info"            => Tone.Info,
        "audit success" or "security audit success"
            or "überwachung erfolgreich"                       => Tone.Ok,
        _                                                     => Tone.Neutral,
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        WmiEventLogEntry entry => For(entry),
        _                      => For(value as string),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
