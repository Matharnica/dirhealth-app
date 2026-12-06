using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class OuBrowserViewModel : ListBrowserViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty] private string  _filterText  = "";
    [ObservableProperty] private AdOU?   _selectedOU;
    [ObservableProperty] private int     _selectedOuUserCount;
    [ObservableProperty] private int     _selectedOuComputerCount;
    [ObservableProperty] private int     _selectedOuGroupCount;
    [ObservableProperty] private bool    _isLoadingCounts;

    /// <summary>Shared sortable/exportable table (S14-3).</summary>
    public TableViewModel<AdOU> Table { get; } = new("Organizational Units", ViewColumns.OrganizationalUnits) { Dn = o => o.DistinguishedName };
    private List<AdOU> _allOUs = new();

    protected override bool IsEmpty => _allOUs.Count == 0;
    public override string EmptyMessage => "No organizational units found.";

    public OuBrowserViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        Table.FilterDescription = () => $"text='{FilterText}'";
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.SelectionChanged += row =>
        {
            SyncTreeSelection(row as AdOU);
            if (row is AdOU ou) _ = SelectOUAsync(ou);
        };
        // R5: the tree and the KPI row follow the table's rows (load and filter)
        Table.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Table.Rows)) RebuildTree(); };
    }

    // ── R5 OU tree (design review M8) ─────────────────────────────────────────
    /// <summary>Top-level nodes of the tree; built from the loaded rows, never from a new query.</summary>
    [ObservableProperty] private List<OuNode> _treeRoots = [];

    public int OuCount          => Table.TotalCount;
    public int TopLevelCount    { get; private set; }
    public int Levels           { get; private set; }
    public int NoDescriptionCount => Table.AllRows.Count(o => string.IsNullOrWhiteSpace(o.Description));

    /// <summary>Page header data state; counts per OU are loaded on selection only.</summary>
    public string DataState => ListDataState.Describe(OuCount, "OU", _lastLoaded);

    private DateTime _lastLoaded = DateTime.MinValue;

    private void RebuildTree()
    {
        var filtered = string.IsNullOrWhiteSpace(FilterText) ? null : Table.FilteredRows;
        var full     = OuTree.Build(Table.AllRows);
        TopLevelCount = full.Count;
        Levels        = OuTree.Levels(full);
        TreeRoots     = filtered is null ? full : OuTree.Build(Table.AllRows, filtered);
        SyncTreeSelection(Table.Selected);
        foreach (var name in new[] { nameof(OuCount), nameof(TopLevelCount), nameof(Levels), nameof(NoDescriptionCount), nameof(DataState) })
            OnPropertyChanged(name);
    }

    /// <summary>Marks the node of the selected OU and expands its ancestors.</summary>
    private void SyncTreeSelection(AdOU? ou)
    {
        foreach (var n in TreeRoots.SelectMany(OuTree.Walk))
        {
            var match = ou is not null && ReferenceEquals(n.Ou, ou);
            if (match) for (var p = n.Parent; p is not null; p = p.Parent) p.IsExpanded = true;
            n.IsSelected = match;
        }
    }

    /// <summary>Selection from the tree: goes through the table, which loads the counts (SelectOUAsync).</summary>
    public void SelectNode(OuNode? node)
    {
        if (node is not null && !ReferenceEquals(Table.SelectedItem, node.Ou)) Table.SelectedItem = node.Ou;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        BeginLoad();
        Table.Clear();
        _allOUs.Clear();
        try
        {
            _allOUs = await _scanner.GetAllOUsAsync();
            _lastLoaded = DateTime.Now;
            Table.SetRows(_allOUs);
            ApplyFilter();
            EndLoad();
        }
        catch (Exception ex) { SetError($"Failed to load OUs: {ex.Message}"); }
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var q = FilterText.Trim();
        Table.SetFilter(string.IsNullOrEmpty(q) ? null : ou =>
            ou.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            ou.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    [RelayCommand]
    public async Task SelectOUAsync(AdOU ou)
    {
        SelectedOU               = ou;
        SelectedOuUserCount      = 0;
        SelectedOuComputerCount  = 0;
        SelectedOuGroupCount     = 0;
        IsLoadingCounts          = true;
        try
        {
            var (users, computers, groups) = await _scanner.GetOUCountsAsync(ou.DistinguishedName);
            SelectedOuUserCount     = users;
            SelectedOuComputerCount = computers;
            SelectedOuGroupCount    = groups;
        }
        catch (Exception ex) { StatusMessage = $"Failed to load OU details: {ex.Message}"; }
        finally { IsLoadingCounts = false; }
    }
}
