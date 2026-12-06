using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class PrivilegedGroupsViewModel : BaseViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private List<PrivilegedGroupSummary>? _groups;

    public int TotalMembers => Groups?.Sum(g => g.MemberCount) ?? 0;
    public int EmptyGroups  => Groups?.Count(g => g.MemberCount == 0 && !g.IsNotFound) ?? 0;

    /// <summary>One row per membership; empty and missing groups keep a row (S14-2).</summary>
    public TableViewModel<PrivilegedMembershipRow> Table { get; } = new("Privileged Groups", ViewColumns.PrivilegedMemberships);

    public PrivilegedGroupsViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
        Table.FilterDescription = () => $"text='{FilterText}'";
    }

    partial void OnGroupsChanged(List<PrivilegedGroupSummary>? value)
    {
        Table.SetRows(value is null ? [] : PrivilegedMembershipRow.From(value));
        foreach (var name in new[] { nameof(GroupCount), nameof(TotalMembers), nameof(EmptyGroups), nameof(NotFoundCount) })
            OnPropertyChanged(name);
    }

    // ── R5 KPI row and filter (loaded groups only — no AD query) ─────────────
    public int GroupCount    => Groups?.Count ?? 0;
    /// <summary>Groups that could not be resolved by SID (S13-1) — a failed lookup, not "0 members".</summary>
    public int NotFoundCount => Groups?.Count(g => g.IsNotFound) ?? 0;

    /// <summary>The last load failed (query error) — the KPI tiles show "not available".</summary>
    [ObservableProperty] private bool _hasError;

    /// <summary>Local filter over the rows (R5 SearchBox).</summary>
    [ObservableProperty] private string _filterText = "";

    partial void OnFilterTextChanged(string value) => Table.SetFilter(Matches(value));

    internal static Func<PrivilegedMembershipRow, bool>? Matches(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        return r => r.Group.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || r.Member.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || r.Status.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasError  = false;
        Groups    = null;
        try
        {
            Groups = await _scanner.GetPrivilegedGroupSummariesAsync();
            OnPropertyChanged(nameof(TotalMembers));
            OnPropertyChanged(nameof(EmptyGroups));
            StatusMessage = $"{Groups.Count} privileged groups · {TotalMembers} total members";
        }
        catch (Exception ex)
        {
            HasError      = true;
            StatusMessage = $"Error: {ex.Message}";
        }
        finally { IsLoading = false; }
    }
}
