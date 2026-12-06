using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class ComputerBrowserViewModel : ListBrowserViewModel
{
    private readonly AdScanner              _scanner;
    private readonly ComputerDetailViewModel _detail;

    [ObservableProperty] private string _filterText = "";
    [ObservableProperty] private bool   _showDetail;

    // S15-6 quick-filter chips. Password/admin chips do not apply to computer accounts.
    [ObservableProperty] private bool _chipDisabled;
    [ObservableProperty] private bool _chipInactive;

    partial void OnChipDisabledChanged(bool value) => ApplyFilter();
    partial void OnChipInactiveChanged(bool value) => ApplyFilter();

    /// <summary>Shared sortable/exportable table (S14-2).</summary>
    public TableViewModel<AdComputer> Table { get; }
    public ComputerDetailViewModel Detail => _detail;

    private List<AdComputer> _allComputers = new();
    private DateTime _lastLoaded = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    protected override bool IsEmpty => _allComputers.Count == 0;
    public override string EmptyMessage => "No computer accounts found.";

    public ComputerBrowserViewModel() : this(null!, null!) { }

    public ComputerBrowserViewModel(AdScanner scanner, ComputerDetailViewModel detail)
    {
        _scanner = scanner;
        _detail  = detail;
        Table = new TableViewModel<AdComputer>("Computers", ViewColumns.Computers) { Dn = c => c.DistinguishedName };
        Table.FilterDescription = () => $"text='{FilterText}', chips={new QuickFilters.ComputerChips(ChipDisabled, ChipInactive)}";
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.SelectionChanged += row => { if (row is AdComputer c) _ = SelectComputerAsync(c); };
        // Polish P1: "Back" closes the detail but keeps the row selected — Enter / double-click on it
        // (TableViewModel.Activated, always the selected row) opens the loaded detail again
        Table.Activated += row => { if (row is AdComputer && _detail is not null) ShowDetail = true; };
        // R5 KPI row: derived from the loaded rows, recounted whenever the row set changes
        Table.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Table.TotalCount)) NotifyKpis(); };
    }

    // ── R5 KPI row and data state (only the rows already loaded — no AD query) ──
    public int ComputerCount => Table.TotalCount;
    public int EnabledCount  => Table.AllRows.Count(c => c.IsEnabled);
    public int DisabledCount => Table.AllRows.Count(c => !c.IsEnabled);
    public int InactiveCount => Table.AllRows.Count(c => QuickFilters.IsInactive(c.LastLogon, DateTime.UtcNow));
    public int EolCount      => Table.AllRows.Count(c => c.IsEol);

    /// <summary>Page header data state: how many rows and when they were read.</summary>
    public string DataState => ListDataState.Describe(ComputerCount, "computer", _lastLoaded);

    private void NotifyKpis()
    {
        foreach (var name in new[] { nameof(ComputerCount), nameof(EnabledCount), nameof(DisabledCount),
                                     nameof(InactiveCount), nameof(EolCount), nameof(DataState) })
            OnPropertyChanged(name);
    }

    /// <summary>R5 Refresh: reads the computers again, past the 5-minute navigation cache.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        InvalidateCache();
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_scanner is null) return;
        if (_allComputers.Count > 0 && DateTime.Now - _lastLoaded < CacheTtl)
        {
            ApplyFilter();
            return;
        }
        BeginLoad();
        Table.Clear();
        _allComputers.Clear();
        try
        {
            _allComputers = await _scanner.GetAllComputersAsync();
            _lastLoaded   = DateTime.Now;
            Table.SetRows(_allComputers);
            ApplyFilter();
            EndLoad();
        }
        catch (Exception ex) { SetError($"Failed to load computers: {ex.Message}"); }
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var query = FilterText.Trim();
        var chips = new QuickFilters.ComputerChips(ChipDisabled, ChipInactive);
        var now   = DateTime.UtcNow;
        if (string.IsNullOrEmpty(query) && !chips.Any) { Table.SetFilter(null); return; }
        Table.SetFilter(c =>
            (string.IsNullOrEmpty(query) ||
             c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             c.OperatingSystem.Contains(query, StringComparison.OrdinalIgnoreCase))
            && QuickFilters.Matches(c, chips, now));
    }

    [RelayCommand]
    public async Task SelectComputerAsync(AdComputer computer)
    {
        if (_detail is null) return;
        ShowDetail = true;
        await _detail.LoadAsync(computer);
    }

    internal void InvalidateCache()
    {
        _lastLoaded = DateTime.MinValue;
        _allComputers.Clear();
    }
}
