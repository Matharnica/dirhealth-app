using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class TimelineViewModel : ListBrowserViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty] private List<AdRecentChange>? _changes;
    [ObservableProperty] private int  _selectedDays = 30;

    public int[] AvailablePeriods { get; } = [7, 30, 90];

    public int CreatedCount  => Changes?.Count(c => c.Action == "Created")  ?? 0;
    public int ModifiedCount => Changes?.Count(c => c.Action == "Modified") ?? 0;

    protected override bool IsEmpty => Changes is { Count: 0 };
    public override string EmptyMessage => $"No changes in the last {SelectedDays} days.";

    /// <summary>Shared sortable/exportable table (S14-3); mirrors Changes.</summary>
    public TableViewModel<AdRecentChange> Table { get; } = new("Recent Changes", ViewColumns.RecentChanges) { Dn = c => c.DistinguishedName };

    public TimelineViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.FilterDescription = () => $"last {SelectedDays} days, text='{FilterText}'";
    }

    partial void OnChangesChanged(List<AdRecentChange>? value)
    {
        Table.SetRows(value ?? []);
        foreach (var name in new[] { nameof(ChangeCount), nameof(CreatedCount), nameof(ModifiedCount), nameof(ComputerChangeCount) })
            OnPropertyChanged(name);
    }

    // ── R5 KPI row and filter (loaded changes only — no AD query) ────────────
    public int ChangeCount         => Changes?.Count ?? 0;
    public int ComputerChangeCount => Changes?.Count(c => c.ObjectType == "Computer") ?? 0;

    /// <summary>Local filter over the rows (R5 SearchBox).</summary>
    [ObservableProperty] private string _filterText = "";

    partial void OnFilterTextChanged(string value) => Table.SetFilter(Matches(value));

    internal static Func<AdRecentChange, bool>? Matches(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        return c => c.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || c.ObjectType.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || c.Action.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || c.DistinguishedName.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnSelectedDaysChanged(int value)
    {
        OnPropertyChanged(nameof(EmptyMessage));
        _ = LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        BeginLoad();
        Changes = null;
        try
        {
            Changes = await _scanner.GetRecentChangesAsync(SelectedDays);
            OnPropertyChanged(nameof(CreatedCount));
            OnPropertyChanged(nameof(ModifiedCount));
            StatusMessage = Changes.Count == 0
                ? $"No changes in the last {SelectedDays} days."
                : $"{Core.Export.Reports.ReportText.Count(Changes.Count, "change")} in the last {SelectedDays} days";
            EndLoad();
        }
        catch (Exception ex) { SetError($"Error: {ex.Message}"); }
    }
}
