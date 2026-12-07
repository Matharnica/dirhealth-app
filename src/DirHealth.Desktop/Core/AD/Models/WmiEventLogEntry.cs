namespace DirHealth.Desktop.Core.AD.Models;

public class WmiEventLogEntry
{
    public DateTime? TimeGenerated { get; set; }
    public string    Level         { get; set; } = "";
    /// <summary>
    /// Win32_NTLogEvent.EventType: 1 Error, 2 Warning, 3 Information, 4 Audit Success, 5 Audit Failure;
    /// 0 = not reported. Language-independent, unlike <see cref="Level"/> (the localized Type text).
    /// </summary>
    public int       EventType     { get; set; }
    public string    Source        { get; set; } = "";
    public string    Message       { get; set; } = "";
}
