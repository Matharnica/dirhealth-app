using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class GpoBrowserViewModel : BaseViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(ShowEmptyState))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(ShowEmptyState))]
    private bool _hasError;

    [ObservableProperty] private string _errorMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder), nameof(ShowEmptyState),
        nameof(GpoCount), nameof(OrphanedCount), nameof(DisabledCount))]
    private List<AdGpo>? _gpos;

    public int GpoCount      => Gpos?.Count ?? 0;
    public int OrphanedCount => Gpos?.Count(g => g.IsOrphaned) ?? 0;
    public int DisabledCount => Gpos?.Count(g => g.IsDisabled) ?? 0;

    // Three distinct content states: not-yet-loaded, loaded-but-empty, error (HasError).
    public bool ShowPlaceholder => !IsLoading && !HasError && Gpos is null;
    public bool ShowEmptyState  => !IsLoading && !HasError && Gpos is { Count: 0 };

    /// <summary>Shared sortable/exportable table (S14-3); mirrors Gpos.</summary>
    public TableViewModel<AdGpo> Table { get; } = new("GPOs", ViewColumns.Gpos) { };

    /// <summary>R5: GPOs linked somewhere and enabled.</summary>
    public int ActiveCount   => Gpos?.Count(g => g.Status == "Active") ?? 0;
    public bool HasLoaded    => Gpos is not null;

    /// <summary>Local filter over the loaded rows (R5 SearchBox) — no AD query.</summary>
    [ObservableProperty] private string _filterText = "";

    public GpoBrowserViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.FilterDescription = () => $"text='{FilterText}'";
    }

    partial void OnGposChanged(List<AdGpo>? value)
    {
        Table.SetRows(value ?? []);
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(HasLoaded));
    }

    partial void OnFilterTextChanged(string value) => Table.SetFilter(Matches(value));

    /// <summary>Case-insensitive match over name, status and GUID; null = no filter.</summary>
    internal static Func<AdGpo, bool>? Matches(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        return g => g.DisplayName.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || g.Status.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || g.Guid.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasError  = false;
        Gpos      = null;
        try
        {
            Gpos = await _scanner.GetAllGposAsync();
            StatusMessage = Gpos.Count == 0
                ? "No group policy objects found."
                : $"{Core.Export.Reports.ReportText.Count(Gpos.Count, "GPO")} — {OrphanedCount} orphaned";
        }
        catch (Exception ex)
        {
            HasError      = true;
            ErrorMessage  = ex.Message;
            StatusMessage = $"Error: {ex.Message}";
        }
        finally { IsLoading = false; }
    }
}
