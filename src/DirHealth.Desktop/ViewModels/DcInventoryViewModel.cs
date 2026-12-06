using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class DcInventoryViewModel : ListBrowserViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty] private List<AdDomainController>? _domainControllers;

    /// <summary>Local filter over the loaded rows (R1b SearchBox) — no AD query.</summary>
    [ObservableProperty] private string _filterText = "";

    public int DcCount  => DomainControllers?.Count ?? 0;
    public int EolCount => DomainControllers?.Count(d => d.IsEol) ?? 0;
    public int GcCount  => DomainControllers?.Count(d => d.IsGlobalCatalog) ?? 0;

    // R1b KPI row: derived from the rows already loaded
    /// <summary>DCs that hold at least one FSMO role.</summary>
    public int FsmoHolderCount => DomainControllers?.Count(d => d.FsmoRoles.Count > 0) ?? 0;
    /// <summary>FSMO roles seen on the DCs of this domain (5 in a forest root, 3 in a child domain).</summary>
    public int FsmoRoleCount   => DomainControllers?.SelectMany(d => d.FsmoRoles).Distinct(StringComparer.OrdinalIgnoreCase).Count() ?? 0;

    protected override bool IsEmpty => DomainControllers is { Count: 0 };
    public override string EmptyMessage => "No domain controllers found.";

    /// <summary>Shared sortable/exportable table (S14-3); mirrors DomainControllers.</summary>
    public TableViewModel<AdDomainController> Table { get; } = new("Domain Controllers", ViewColumns.DomainControllers) { Dn = d => d.DistinguishedName };

    public DcInventoryViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.FilterDescription = () => $"text='{FilterText}'";
    }

    partial void OnDomainControllersChanged(List<AdDomainController>? value)
    {
        Table.SetRows(value ?? []);
        OnPropertyChanged(nameof(DcCount));
        OnPropertyChanged(nameof(EolCount));
        OnPropertyChanged(nameof(GcCount));
        OnPropertyChanged(nameof(FsmoHolderCount));
        OnPropertyChanged(nameof(FsmoRoleCount));
    }

    partial void OnFilterTextChanged(string value) => Table.SetFilter(Matches(value));

    /// <summary>Case-insensitive substring match over name, OS, version, FSMO roles and DN; null = no filter.</summary>
    internal static Func<AdDomainController, bool>? Matches(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        return d => Has(d.Name) || Has(d.OperatingSystem) || Has(d.OsVersion) || Has(d.FsmoRolesText) || Has(d.DistinguishedName);
        bool Has(string? s) => s?.Contains(t, StringComparison.OrdinalIgnoreCase) == true;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        BeginLoad();
        DomainControllers = null;
        try
        {
            DomainControllers = await _scanner.GetAllDomainControllersAsync();
            StatusMessage = EolCount > 0
                ? $"{Core.Export.Reports.ReportText.Count(DcCount, "DC")} — {EolCount} on end-of-life OS"
                : $"{Core.Export.Reports.ReportText.Count(DcCount, "domain controller")} found";
            EndLoad();
        }
        catch (Exception ex) { SetError($"Error: {ex.Message}"); }
    }
}
