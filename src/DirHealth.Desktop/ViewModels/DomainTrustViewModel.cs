using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class DomainTrustViewModel : ListBrowserViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty] private List<AdDomainTrust>? _trusts;

    public int TrustCount         => Trusts?.Count ?? 0;
    public int BidirectionalCount => Trusts?.Count(t => t.IsBidirectional) ?? 0;
    public int ForestTrustCount   => Trusts?.Count(t => t.IsForestTrust) ?? 0;

    protected override bool IsEmpty => Trusts is { Count: 0 };
    public override string EmptyMessage => "No domain trusts found.";

    /// <summary>Shared sortable/exportable table (S14-3); mirrors Trusts.</summary>
    public TableViewModel<AdDomainTrust> Table { get; } = new("Domain Trusts", ViewColumns.Trusts) { };

    public DomainTrustViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.FilterDescription = () => $"text='{FilterText}'";
    }

    partial void OnTrustsChanged(List<AdDomainTrust>? value)
    {
        Table.SetRows(value ?? []);
        foreach (var name in new[] { nameof(TrustCount), nameof(BidirectionalCount), nameof(ForestTrustCount), nameof(DownlevelCount) })
            OnPropertyChanged(name);
    }

    // ── R5 KPI row and filter (loaded trusts only — no AD query) ─────────────
    /// <summary>Downlevel (NT4) trusts: no Kerberos (see CellChips.TrustType).</summary>
    public int DownlevelCount => Trusts?.Count(t => t.TrustType.StartsWith("Downlevel", StringComparison.OrdinalIgnoreCase)) ?? 0;

    /// <summary>Local filter over the rows (R5 SearchBox).</summary>
    [ObservableProperty] private string _filterText = "";

    partial void OnFilterTextChanged(string value) => Table.SetFilter(Matches(value));

    internal static Func<AdDomainTrust, bool>? Matches(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        return r => r.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || r.TrustType.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || r.Direction.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        BeginLoad();
        Trusts = null;
        try
        {
            Trusts = await _scanner.GetDomainTrustsAsync();
            OnPropertyChanged(nameof(TrustCount));
            OnPropertyChanged(nameof(BidirectionalCount));
            OnPropertyChanged(nameof(ForestTrustCount));
            StatusMessage = Trusts.Count == 0
                ? "No domain trusts found."
                : $"{Core.Export.Reports.ReportText.Count(Trusts.Count, "trust")} found";
            EndLoad();
        }
        catch (Exception ex) { SetError($"Error: {ex.Message}"); }
    }
}
