using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DirHealth.Desktop.Core.Storage;

public class WindowStateData
{
    public double Left       { get; set; } = double.NaN;
    public double Top        { get; set; } = double.NaN;
    public double Width      { get; set; } = 1100;
    public double Height     { get; set; } = 700;
    public bool   Maximized  { get; set; } = false;

    /// <summary>True when the values came from window-state.json (not written back to the file).</summary>
    [JsonIgnore]
    public bool   FromFile   { get; set; }
}

/// <summary>
/// Backlog 2026-12-07: fits the start size of the main window into the screen's work area. The default
/// 1100×700 is larger than the work area of a 1366×768 screen at 125 % (≈1093×574 logical px), so the
/// window opened with its bottom (status bar) below the taskbar.
/// First start (no saved state): the default size, at most 90 % of the work area. Saved state: kept,
/// unless it is larger than the work area — then it is fitted to it and centred again (the saved
/// position belonged to a window that did not fit). Never below the window minimum 960×560
/// (MainWindow.xaml MinWidth/MinHeight). Pure — tested without a window.
/// What it does NOT handle: other monitors' work areas (WPF only reports the primary one) — a saved
/// size is only reduced when it is larger than the primary work area.
/// </summary>
public static class WindowPlacement
{
    public const double DefaultWidth    = 1100;
    public const double DefaultHeight   = 700;
    public const double MinWidth        = 960;
    public const double MinHeight       = 560;
    public const double FirstStartShare = 0.9;

    public static WindowStateData Fit(WindowStateData state, double workWidth, double workHeight)
    {
        var saved = state.FromFile && Valid(state.Width) && Valid(state.Height);
        double width, height;
        if (saved)
        {
            width  = Valid(workWidth)  ? Math.Min(state.Width,  workWidth)  : state.Width;
            height = Valid(workHeight) ? Math.Min(state.Height, workHeight) : state.Height;
        }
        else
        {
            width  = Valid(workWidth)  ? Math.Min(DefaultWidth,  Math.Floor(workWidth  * FirstStartShare)) : DefaultWidth;
            height = Valid(workHeight) ? Math.Min(DefaultHeight, Math.Floor(workHeight * FirstStartShare)) : DefaultHeight;
        }
        width  = Math.Max(width,  MinWidth);
        height = Math.Max(height, MinHeight);

        // a shrunk saved window, or no valid saved size at all: centre it (NaN = CenterScreen)
        var keepPosition = saved && width == state.Width && height == state.Height;
        return new WindowStateData
        {
            Left      = keepPosition ? state.Left : double.NaN,
            Top       = keepPosition ? state.Top  : double.NaN,
            Width     = width,
            Height    = height,
            Maximized = state.Maximized,
            FromFile  = state.FromFile,
        };
    }

    private static bool Valid(double v) => !double.IsNaN(v) && !double.IsInfinity(v) && v > 0;
}

public class WindowStateStore
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DirHealth", "window-state.json");

    public WindowStateData Load()
    {
        try
        {
            if (File.Exists(Path) && JsonSerializer.Deserialize<WindowStateData>(File.ReadAllText(Path)) is { } saved)
            {
                saved.FromFile = true;
                return saved;
            }
        }
        catch { }
        return new WindowStateData();
    }

    public void Save(WindowStateData data)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, JsonSerializer.Serialize(data));
        }
        catch { }
    }
}
