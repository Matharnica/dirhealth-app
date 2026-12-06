using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;

namespace DirHealth.Desktop.ViewModels;

public partial class DataQualityViewModel : BaseViewModel
{
    private readonly AdScanner   _scanner;
    private readonly CsvExporter _csvExporter = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(ShowEmptyState))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(ShowEmptyState))]
    private bool _hasError;

    [ObservableProperty] private string _errorMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(ShowEmptyState))]
    private List<AdAttributeCompleteness>? _attributes;

    [ObservableProperty] private int _totalUsers;

    partial void OnAttributesChanged(List<AdAttributeCompleteness>? value)
    {
        foreach (var name in new[] { nameof(Rows), nameof(AttributeCount), nameof(LowCount), nameof(AverageLabel) })
            OnPropertyChanged(name);
    }

    // ── R5 (design review N9): sorted by gap, bar colour by threshold, KPI row ─
    /// <summary>Display rows, the biggest gap first. The CSV export keeps the scanner's order.</summary>
    public IReadOnlyList<DataQualityRow> Rows => DataQualityRow.From(Attributes);
    public int AttributeCount => Attributes?.Count ?? 0;
    /// <summary>Attributes filled for less than <see cref="DataQualityRow.LowThreshold"/> % of the users.</summary>
    public int LowCount       => Rows.Count(r => r.Level == DataQualityLevel.Low);
    public string AverageLabel => Attributes is { Count: > 0 } a ? $"{a.Average(x => x.Percent):0}%" : "—";

    public bool ShowPlaceholder => !IsLoading && !HasError && Attributes is null;
    public bool ShowEmptyState  => !IsLoading && !HasError && TotalUsers == 0 && Attributes is not null;

    public DataQualityViewModel(AdScanner scanner) { _scanner = scanner; }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading  = true;
        HasError   = false;
        Attributes = null;
        try
        {
            var result = await _scanner.GetDataQualityAsync();
            TotalUsers = result.TotalUsers;
            Attributes = result.Attributes;
            OnPropertyChanged(nameof(TotalUsers));
            ExportCsvCommand.NotifyCanExecuteChanged();
            StatusMessage = result.TotalUsers == 0
                ? "No user accounts found."
                : $"{Core.Export.Reports.ReportText.Count(result.TotalUsers, "user account")} analysed";
        }
        catch (Exception ex)
        {
            HasError      = true;
            ErrorMessage  = ex.Message;
            StatusMessage = $"Error: {ex.Message}";
        }
        finally { IsLoading = false; }
    }

    [RelayCommand(CanExecute = nameof(HasData))]
    public void ExportCsv()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName   = $"DirHealth-DataQuality-{DateTime.Now:yyyyMMdd}",
            DefaultExt = ".csv",
            Filter     = "CSV files|*.csv"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            _csvExporter.ExportDataQuality(Attributes!, dlg.FileName);
            // Paket 3 F-08: every export gets its .meta.txt (SHA-256, who/where/when)
            ExportMetadata.WriteFor(dlg.FileName, ExportMetadata.SafeContext(_scanner is null ? null : _scanner.GetExportContext),
                "Data quality", "", Attributes!.Count);
            StatusMessage = $"Exported: {System.IO.Path.GetFileName(dlg.FileName)} (+ .meta.txt)";
        }
        catch (Exception ex) { StatusMessage = $"Export failed: {ex.Message}"; }
    }

    private bool HasData() => Attributes is { Count: > 0 } && TotalUsers > 0;
}

/// <summary>How complete an attribute is (R5): below 60 % = low (warn), from 90 % = good (ok).</summary>
public enum DataQualityLevel { Low, Medium, Good }

/// <summary>One bar of the data quality view (R5); wraps the scanner's row, adds level and chip text.</summary>
public sealed record DataQualityRow(AdAttributeCompleteness Item, DataQualityLevel Level)
{
    public const double LowThreshold  = 60;
    public const double GoodThreshold = 90;

    public string AttributeName => Item.AttributeName;
    public string CountLabel    => Item.CountLabel;
    public string PercentLabel  => Item.PercentLabel;
    public double Percent       => Item.Percent;
    /// <summary>
    /// What the fill rate means, in words that are not severities (polish P2, re-review NM2): "Low" read
    /// like the finding severity Low. The colour by threshold stays (Sparse = warn, Good = ok).
    /// </summary>
    public string LevelText     => TextOf(Level);

    public static string TextOf(DataQualityLevel level) => level switch
    {
        DataQualityLevel.Low  => "Sparse",
        DataQualityLevel.Good => "Good",
        _                     => "Partial",
    };

    public static DataQualityLevel LevelOf(double percent) =>
        percent < LowThreshold ? DataQualityLevel.Low : percent >= GoodThreshold ? DataQualityLevel.Good : DataQualityLevel.Medium;

    /// <summary>Lowest completeness first; equal values by name.</summary>
    public static IReadOnlyList<DataQualityRow> From(IEnumerable<AdAttributeCompleteness>? items) =>
        items is null ? [] :
        items.OrderBy(i => i.Percent).ThenBy(i => i.AttributeName, StringComparer.OrdinalIgnoreCase)
             .Select(i => new DataQualityRow(i, LevelOf(i.Percent))).ToList();
}
