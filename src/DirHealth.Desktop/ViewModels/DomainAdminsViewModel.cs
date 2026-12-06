using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

public partial class DomainAdminsViewModel : BaseViewModel
{
    private readonly AdScanner _scanner;

    [ObservableProperty] private bool          _isLoading;
    [ObservableProperty] private AdGroupDetail? _group;

    public TableViewModel<AdGroupMember> Table { get; } = new("Domain Admins", ViewColumns.GroupMembers)
    {
        Dn  = m => m.DistinguishedName,
        Sam = m => m.SamAccountName,
    };

    public DomainAdminsViewModel(AdScanner scanner)
    {
        _scanner = scanner;
        if (scanner is not null) Table.ContextProvider = scanner.GetExportContext;
    }

    partial void OnGroupChanged(AdGroupDetail? value)
    {
        Table.SetRows(value?.Members ?? []);
        foreach (var name in new[] { nameof(MemberCount), nameof(UserMemberCount), nameof(NestedGroupCount),
                                     nameof(OtherMemberCount), nameof(IsResolved), nameof(IsUnresolved),
                                     nameof(HasMembers), nameof(MembersNotice) })
            OnPropertyChanged(name);
    }

    // ── R5 KPI row and banner (from the loaded group only — no AD query) ──────
    /// <summary>The last load failed (query error) — the KPI tiles show "not available".</summary>
    [ObservableProperty] private bool _hasError;

    /// <summary>Local filter over the members (R5 SearchBox).</summary>
    [ObservableProperty] private string _filterText = "";

    partial void OnFilterTextChanged(string value) => Table.SetFilter(Matches(value));

    internal static Func<AdGroupMember, bool>? Matches(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        return m => m.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || m.SamAccountName.Contains(t, StringComparison.OrdinalIgnoreCase)
                 || m.DistinguishedName.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    public int MemberCount      => Group?.Members.Count ?? 0;
    public int UserMemberCount  => Group?.Members.Count(m => m.ObjectType == "User") ?? 0;
    public int NestedGroupCount => Group?.Members.Count(m => m.ObjectType == "Group") ?? 0;
    public int OtherMemberCount => MemberCount - UserMemberCount - NestedGroupCount;

    /// <summary>S13-1: the group was found by its SID (an unresolved group has no DN).</summary>
    public bool IsResolved   => Group is not null && !string.IsNullOrEmpty(Group.DistinguishedName);
    public bool IsUnresolved => Group is not null && string.IsNullOrEmpty(Group.DistinguishedName);
    public bool HasMembers   => IsResolved && MemberCount > 0;

    /// <summary>
    /// Neutral hint above the members (design review M7): membership itself is not a finding — the red
    /// alarm for every state > 0 wore out the meaning of red. Findings (e.g. stale admins) come from the scan.
    /// </summary>
    public string MembersNotice => MemberCount == 1
        ? "1 account has domain admin rights."
        : $"{MemberCount} accounts have domain admin rights.";

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasError  = false;
        Group     = null;
        try
        {
            Group         = await _scanner.GetDomainAdminsAsync();
            // S13-1: a group that could not be resolved says why instead of "0 members"
            StatusMessage = string.IsNullOrEmpty(Group.DistinguishedName)
                ? $"{Group.Name}: {Group.Description}"
                : $"{Core.Export.Reports.ReportText.Count(Group.Members.Count, "member")} in {Group.Name}";
        }
        catch (Exception ex)
        {
            HasError      = true;
            StatusMessage = $"Error: {ex.Message}";
        }
        finally { IsLoading = false; }
    }
}
