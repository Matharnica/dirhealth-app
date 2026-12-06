using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using static DirHealth.Desktop.ViewModels.Tables.ChipColumns;

namespace DirHealth.Desktop.ViewModels.Tables;

/// <summary>
/// Column definitions for every shared table except users (S14-2, S14-3). One place per
/// view: the grid and the CSV export both read from here.
/// </summary>
public static class ViewColumns
{
    private const string LastLogon = UserColumns.LastLogonHeader;

    public static IReadOnlyList<TableColumn<AdComputer>> Computers { get; } =
    [
        new("Name",              c => c.Name,            nameof(AdComputer.Name), monospace: true),
        new("Operating System",  c => c.OperatingSystem, nameof(AdComputer.OperatingSystem)),
        new("OS Version",        c => c.OsVersion,       nameof(AdComputer.OsVersion)),
        Chip(new TableColumn<AdComputer>("Enabled", c => c.IsEnabled, nameof(AdComputer.IsEnabled), yesNo: true),
             c => CellChips.Enabled(c.IsEnabled)),
        Chip(new TableColumn<AdComputer>("Domain Controller", c => c.IsDomainController, nameof(AdComputer.IsDomainController), yesNo: true),
             c => CellChips.DomainController(c.IsDomainController)),
        Chip(new TableColumn<AdComputer>("End of Life", c => c.IsEol, nameof(AdComputer.IsEol), yesNo: true),
             c => CellChips.EndOfLife(c.IsEol)),
        new(LastLogon,           c => c.LastLogon,       nameof(AdComputer.LastLogon), "yyyy-MM-dd", monospace: true),
        new("OU",                c => c.Ou,              nameof(AdComputer.Ou)),
    ];

    public static IReadOnlyList<TableColumn<AdUser>> PasswordReport { get; } =
    [
        new("Display Name",      u => u.DisplayName,     nameof(AdUser.DisplayName)),
        new("sAMAccountName",    u => u.SamAccountName,  nameof(AdUser.SamAccountName), monospace: true),
        new("Email",             u => u.Email,           nameof(AdUser.Email)),
        // R5/M6: the grid shows a chip — "Expired 4 d ago" apart from "in 12 days" (thresholds of
        // DaysToExpiryColorConverter); the converter key stays for any plain rendering of this column
        Chip(new TableColumn<AdUser>("Expires In (d)", u => u.DaysUntilPasswordExpiry, nameof(AdUser.DaysUntilPasswordExpiry),
                 "0' days'", exportFormat: "0", foregroundConverterKey: "DaysToExpiryColor"),
             u => CellChips.PasswordExpiry(u.DaysUntilPasswordExpiry)),
        new("Password Expires",  u => u.PasswordExpires, nameof(AdUser.PasswordExpires), "yyyy-MM-dd", monospace: true),
        new("Password Last Set", u => u.PasswordLastSet, nameof(AdUser.PasswordLastSet), "yyyy-MM-dd", monospace: true),
        new("OU",                u => u.Ou,              nameof(AdUser.Ou)),
    ];

    public static IReadOnlyList<TableColumn<AdGroupMember>> GroupMembers { get; } =
    [
        new("Name",              m => m.Name,              nameof(AdGroupMember.Name)),
        new("sAMAccountName",    m => m.SamAccountName,    nameof(AdGroupMember.SamAccountName), monospace: true),
        Chip(new TableColumn<AdGroupMember>("Type", m => m.ObjectType, nameof(AdGroupMember.ObjectType)),
             m => CellChips.MemberType(m.ObjectType)),
        new("Distinguished Name",m => m.DistinguishedName, nameof(AdGroupMember.DistinguishedName), monospace: true),
    ];

    public static IReadOnlyList<TableColumn<AdGroup>> Groups { get; } =
    [
        new("Name",              g => g.Name,        nameof(AdGroup.Name)),
        new("Scope",             g => g.GroupScope,  nameof(AdGroup.GroupScope)),
        new("Members",           g => g.MemberCount, nameof(AdGroup.MemberCount)),
        new("Description",       g => g.Description, nameof(AdGroup.Description)),
        new("Distinguished Name",g => g.DistinguishedName),
    ];

    public static IReadOnlyList<TableColumn<PrivilegedMembershipRow>> PrivilegedMemberships { get; } =
    [
        new("Group",  r => r.Group,  nameof(PrivilegedMembershipRow.Group)),
        new("Member", r => r.Member, nameof(PrivilegedMembershipRow.Member)),
        Chip(new TableColumn<PrivilegedMembershipRow>("Status", r => r.Status, nameof(PrivilegedMembershipRow.Status)),
             r => CellChips.PrivilegedStatus(r.Status)),
        new("Risk",   r => r.Risk,   nameof(PrivilegedMembershipRow.Risk)),
    ];

    public static IReadOnlyList<TableColumn<AdDomainController>> DomainControllers { get; } =
    [
        new("Name",              d => d.Name,            nameof(AdDomainController.Name), monospace: true),
        new("Operating System",  d => d.OperatingSystem, nameof(AdDomainController.OperatingSystem)),
        new("OS Version",        d => d.OsVersion,       nameof(AdDomainController.OsVersion)),
        new("Global Catalog",    d => d.IsGlobalCatalog, nameof(AdDomainController.IsGlobalCatalog), yesNo: true),
        new("FSMO Roles",        d => d.FsmoRolesText,   nameof(AdDomainController.FsmoRolesText)),
        new(LastLogon,           d => d.LastLogon,       nameof(AdDomainController.LastLogon), "yyyy-MM-dd", monospace: true),
        Chip(new TableColumn<AdDomainController>("End of Life", d => d.IsEol, nameof(AdDomainController.IsEol), yesNo: true),
             d => CellChips.EndOfLife(d.IsEol)),
        new("EOL Date",          d => d.EolDate,         nameof(AdDomainController.EolDate), "yyyy-MM-dd"),
        new("Distinguished Name",d => d.DistinguishedName),
    ];

    public static IReadOnlyList<TableColumn<AdDomainTrust>> Trusts { get; } =
    [
        new("Name",         t => t.Name,          nameof(AdDomainTrust.Name)),
        Chip(new TableColumn<AdDomainTrust>("Type", t => t.TrustType, nameof(AdDomainTrust.TrustType)),
             t => CellChips.TrustType(t.TrustType)),
        new("Direction",    t => t.Direction,     nameof(AdDomainTrust.Direction)),
        Chip(new TableColumn<AdDomainTrust>("Forest Trust", t => t.IsForestTrust, nameof(AdDomainTrust.IsForestTrust), yesNo: true),
             t => CellChips.ForestTrust(t.IsForestTrust)),
    ];

    public static IReadOnlyList<TableColumn<AdGpo>> Gpos { get; } =
    [
        // R5/N7: the GUID is export-only — in the grid it was cut off and of no use; it shows as the
        // tooltip of the name instead. Export-only columns are written by every export, also with
        // "Visible columns only" (TableViewModel.ExportColumns).
        new("Display Name", g => g.DisplayName, nameof(AdGpo.DisplayName), toolTipPath: nameof(AdGpo.Guid)),
        Chip(new TableColumn<AdGpo>("Status", g => g.Status, nameof(AdGpo.Status)),
             g => CellChips.GpoStatus(g.Status)),
        new("Links",        g => g.LinkCount,   nameof(AdGpo.LinkCount)),
        new("Created",      g => g.WhenCreated, nameof(AdGpo.WhenCreated), "yyyy-MM-dd", monospace: true),
        new("Changed",      g => g.WhenChanged, nameof(AdGpo.WhenChanged), "yyyy-MM-dd", monospace: true),
        new("GUID",         g => g.Guid),
    ];

    public static IReadOnlyList<TableColumn<AdOU>> OrganizationalUnits { get; } =
    [
        new("Name",               o => o.Name,              nameof(AdOU.Name)),
        new("Description",        o => o.Description,       nameof(AdOU.Description)),
        new("Distinguished Name", o => o.DistinguishedName, nameof(AdOU.DistinguishedName), monospace: true),
    ];

    public static IReadOnlyList<TableColumn<AdRecentChange>> RecentChanges { get; } =
    [
        new("Type",            c => c.ObjectType,     nameof(AdRecentChange.ObjectType)),
        new("Name",            c => c.Name,           nameof(AdRecentChange.Name)),
        Chip(new TableColumn<AdRecentChange>("Action", c => c.Action, nameof(AdRecentChange.Action)),
             c => CellChips.ChangeAction(c.Action)),
        new("Changed (local)", c => c.ChangedAtLocal, nameof(AdRecentChange.ChangedAtLocal), "yyyy-MM-dd HH:mm", monospace: true),
        new("Distinguished Name", c => c.DistinguishedName),
    ];

    public static IReadOnlyList<TableColumn<AdSearchResult>> SearchResults { get; } =
    [
        new("Type",           r => r.TypeLabel,      nameof(AdSearchResult.TypeIcon), width: 52,
            toolTipPath: nameof(AdSearchResult.TypeLabel)),
        new("Name",           r => r.Name,           nameof(AdSearchResult.Name)),
        new("Display Name",   r => r.DisplayName,    nameof(AdSearchResult.DisplayName)),
        new("sAMAccountName", r => r.SamAccountName, nameof(AdSearchResult.SamAccountName), monospace: true),
        new("Email",          r => r.Email,          nameof(AdSearchResult.Email)),
        new("Enabled",        r => r.IsEnabled,      nameof(AdSearchResult.IsEnabled), yesNo: true),
        new("OU",             r => r.OU,             nameof(AdSearchResult.OU)),
        new("SID",            r => r.Sid),
        new("Distinguished Name", r => r.DistinguishedName),
    ];

    /// <summary>Objects behind a finding — the finding card's table (S16-2).</summary>
    public static IReadOnlyList<TableColumn<AffectedObject>> AffectedObjects { get; } =
    [
        new("Name",   o => o.Name,   nameof(AffectedObject.Name)),
        new("Type",   o => o.Type,   nameof(AffectedObject.Type)),
        new("Detail", o => o.Detail, nameof(AffectedObject.Detail)),
        new("Exception", o => o.ExceptionLabel, nameof(AffectedObject.ExceptionLabel)),
        new("Distinguished Name", o => o.DistinguishedName, nameof(AffectedObject.DistinguishedName), monospace: true),
        new("SID",    o => o.Sid),
    ];

    /// <summary>User detail "Member Of" and the dossier groups CSV (S15-4/S15-5).</summary>
    public static IReadOnlyList<TableColumn<AdUserGroup>> UserGroups => UserDossierExporter.GroupColumns;

    /// <summary>Dossier findings CSV (S15-5).</summary>
    public static IReadOnlyList<TableColumn<AdFinding>> UserFindings => UserDossierExporter.FindingColumns;
}
