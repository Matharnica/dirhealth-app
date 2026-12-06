using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

/// <summary>
/// User detail (S15-4) and the single-user security dossier export (S15-5). Used by the user
/// browser and by the search (each with its own instance).
/// </summary>
public partial class UserDetailViewModel : BaseViewModel
{
    private readonly AdScanner? _scanner;

    /// <summary>PDF save dialog; replaced in tests.</summary>
    public static Func<string, string?> PickPdfPath { get; set; } = DefaultPickPdfPath;

    /// <summary>Current findings of the last scan (set by the app) — for "Affected by Findings".</summary>
    public Func<IReadOnlyList<AdFinding>>? FindingsProvider { get; set; }

    /// <summary>Last scan time for the dossier metadata (set by the app).</summary>
    public Func<string>? ScanTimeProvider { get; set; }

    [ObservableProperty] private AdUser?   _user;
    [ObservableProperty] private bool      _isLoading;
    /// <summary>Set when the group lookup failed — distinct from "no groups" (S13-2).</summary>
    [ObservableProperty] private string?   _groupsError;
    [ObservableProperty] private DateTime? _lastLogonThisDc;
    [ObservableProperty] private bool      _isTier0;
    [ObservableProperty] private List<DetailRow> _attributes = [];
    /// <summary>R6: the attribute rows grouped for the panel (the dossier keeps the flat list).</summary>
    [ObservableProperty] private List<DetailGroup> _attributeGroups = [];
    /// <summary>R6: risky account properties as chips above everything else — only loaded data.</summary>
    [ObservableProperty] private List<RiskFlag> _riskFlags = [];
    [ObservableProperty] private List<AdFinding> _affectedFindings = [];

    /// <summary>All groups (direct / nested / primary) — kept for the PDF and tests.</summary>
    public ObservableCollection<AdUserGroup> Groups { get; } = new();

    /// <summary>"Member Of" as the shared table (S15-4).</summary>
    public TableViewModel<AdUserGroup> GroupsTable { get; } = new("User Groups", ViewColumns.UserGroups)
    {
        Dn  = g => g.DistinguishedName,
        Sid = g => g.Sid,
    };

    public int GroupCount   => Groups.Count;
    public int FindingCount => AffectedFindings.Count;
    public bool HasGroups   => GroupCount > 0;
    public bool HasFindings => FindingCount > 0;
    public bool HasRiskFlags   => RiskFlags.Count > 0;
    /// <summary>"No risk flags" text — only once a user is loaded.</summary>
    public bool HasNoRiskFlags => User is not null && RiskFlags.Count == 0;
    public bool IsDisabled     => User is { IsEnabled: false };
    /// <summary>Second header line: sAMAccountName and mail (the UPN is not loaded).</summary>
    public string Subtitle => User is null ? "" :
        string.IsNullOrEmpty(User.Email) ? User.SamAccountName : $"{User.SamAccountName}  ·  {User.Email}";

    public UserDetailViewModel(AdScanner? scanner)
    {
        _scanner = scanner;
        if (scanner is not null) GroupsTable.ContextProvider = scanner.GetExportContext;
    }

    partial void OnAttributesChanged(List<DetailRow> value) => AttributeGroups = DetailGroups.Build(value);

    partial void OnRiskFlagsChanged(List<RiskFlag> value)
    {
        OnPropertyChanged(nameof(HasRiskFlags));
        OnPropertyChanged(nameof(HasNoRiskFlags));
    }

    partial void OnAffectedFindingsChanged(List<AdFinding> value)
    {
        OnPropertyChanged(nameof(FindingCount));
        OnPropertyChanged(nameof(HasFindings));
        OnPropertyChanged(nameof(AffectedFindingRows));
    }

    /// <summary>"Affected by Findings" as shown: short title, full title as tooltip (polish P2, NM3).
    /// The dossier keeps <see cref="AffectedFindings"/> with the full titles.</summary>
    public List<AffectedFindingRow> AffectedFindingRows => AffectedFindings.Select(f => new AffectedFindingRow(f)).ToList();

    public async Task LoadAsync(AdUser user)
    {
        User            = user;
        IsLoading       = true;
        GroupsError     = null;
        LastLogonThisDc = null;
        IsTier0         = false;
        Groups.Clear();
        GroupsTable.Clear();
        RiskFlags        = UserRiskFlags.For(user);
        Attributes       = UserDetailRows.Build(user, null);
        AffectedFindings = UserDetailRows.FindingsFor(user, FindingsProvider?.Invoke() ?? []);
        try
        {
            if (_scanner is null) return;
            string? lastLogonError = null;
            try { LastLogonThisDc = await _scanner.GetLastLogonOnConnectedDcAsync(user.DistinguishedName); }
            catch (Exception ex) { LastLogonThisDc = null; lastLogonError = ex.Message; } // detail stays useful; the row shows the error
            Attributes = UserDetailRows.Build(user, LastLogonThisDc, lastLogonError);

            var groups = await _scanner.GetUserGroupsAsync(user.DistinguishedName);
            GroupPaths.Assign(user.SamAccountName, groups);
            foreach (var g in groups) Groups.Add(g);
            GroupsTable.SetRows(groups);
            IsTier0 = groups.Any(g => g.IsTier0);
        }
        catch (Exception ex)
        {
            GroupsError   = $"Group memberships could not be loaded: {ex.Message}";
            StatusMessage = GroupsError;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(GroupCount));
            OnPropertyChanged(nameof(HasGroups));
            ExportPdfCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Dossier for the current user, or null when none is loaded.</summary>
    public UserDossier? BuildDossier() =>
        User is null ? null : new UserDossier(
            User, Attributes, Groups.ToList(), AffectedFindings,
            SafeContext(), ScanTimeProvider?.Invoke() ?? "unknown", DateTime.UtcNow, ExportMetadata.AppVersion);

    private ExportContext SafeContext()
    {
        try { return _scanner?.GetExportContext() ?? new ExportContext("unknown", "unknown", Environment.UserName); }
        catch { return new ExportContext("unknown", "unknown", Environment.UserName); }
    }

    /// <summary>"Export dossier…": PDF + groups/findings CSVs + .meta.txt files (S15-5).</summary>
    [RelayCommand(CanExecute = nameof(HasUser))]
    public void ExportPdf()
    {
        var dossier = BuildDossier();
        if (dossier is null) return;
        if (IsLoading) { StatusMessage = "Still loading — try again in a moment."; return; }
        var path = PickPdfPath($"DirHealth-User-{dossier.User.SamAccountName}-{DateTime.Now:yyyyMMdd}");
        if (path is null) return;
        try
        {
            var files = UserDossierExporter.Export(dossier, path);
            StatusMessage = $"Exported dossier: {string.Join(", ", files.Select(Path.GetFileName))} (+ .meta.txt)";
        }
        catch (Exception ex) { StatusMessage = $"Export failed: {ex.Message}"; }
    }

    private static string? DefaultPickPdfPath(string suggestedName)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName   = suggestedName,
            DefaultExt = ".pdf",
            Filter     = "PDF files|*.pdf",
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private bool HasUser() => User is not null;

    partial void OnUserChanged(AdUser? value)
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(HasNoRiskFlags));
        ExportPdfCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>One chip of the "Risk flags" row (R6): short text, colour role, explanation.</summary>
public record RiskFlag(string Text, Tone Kind, string Explanation);

/// <summary>
/// Risk flags of a user (R6, design review M11): what makes the account attackable, taken only from
/// attributes the browser/search already loaded — no extra AD query. Tier 0 membership is shown in
/// the header (it needs the group lookup). Pure, testable.
/// </summary>
public static class UserRiskFlags
{
    public static List<RiskFlag> For(AdUser u)
    {
        var flags = new List<RiskFlag>();
        if (u.HasSpn && u.IsEnabled)
            flags.Add(new("Kerberoastable (SPN)", Tone.Warn, "Enabled account with a servicePrincipalName — its service ticket can be cracked offline."));
        else if (u.HasSpn)
            flags.Add(new("SPN set (disabled)", Tone.Neutral, "The account has a servicePrincipalName but is disabled."));
        if (u.PreAuthNotRequired)
            flags.Add(new("AS-REP roastable", Tone.Warn, "Kerberos pre-authentication is not required (DONT_REQ_PREAUTH)."));
        if (u.Delegation == "Unconstrained")
            flags.Add(new("Unconstrained delegation", Tone.Warn, "TRUSTED_FOR_DELEGATION: services of this account can impersonate any user."));
        else if (u.Delegation == "Constrained (any protocol)")
            flags.Add(new("Constrained delegation (any protocol)", Tone.Warn, "Protocol transition: the account can request tickets for users without their password."));
        else if (!string.IsNullOrEmpty(u.Delegation))
            flags.Add(new($"{u.Delegation} delegation", Tone.Info, "The account may delegate to the services listed in msDS-AllowedToDelegateTo."));
        if (u.PasswordNotRequired)
            flags.Add(new("Password not required", Tone.Warn, "PASSWD_NOTREQD: the account may have an empty password."));
        if (u.PasswordNeverExpires)
            flags.Add(new("Password never expires", Tone.Warn, "DONT_EXPIRE_PASSWORD is set."));
        if (u.AdminCount)
            flags.Add(new("adminCount = 1", Tone.Info, "Protected by AdminSDHolder — currently or formerly a privileged account."));
        return flags;
    }
}

/// <summary>One attribute line of the panel (R6). <see cref="Secondary"/> is a second, monospaced line (e.g. the manager's DN).</summary>
public record DetailItem(string Label, string Value, bool Warn = false, bool Mono = false, string? Secondary = null);

/// <summary>A titled block of attribute lines (R6).</summary>
public record DetailGroup(string Title, List<DetailItem> Items);

/// <summary>One line of "Affected by Findings" (polish P2): severity, short title, full title as tooltip, how to fix.</summary>
public sealed record AffectedFindingRow(AdFinding Finding)
{
    public FindingSeverity Severity    => Finding.Severity;
    public string          Title       => FindingTitles.Short(Finding);
    public string          FullTitle   => Finding.Title;
    public string          Remediation => Finding.Remediation;
}

/// <summary>
/// Groups the flat <see cref="DetailRow"/> list of <see cref="UserDetailRows"/> for the panel
/// (R6, design review M11): Identity · Logon &amp; password · Kerberos &amp; privileges · Organisation.
/// Every row lands in exactly one group; a label this mapping does not know goes to "Other", so a new
/// row in UserDetailRows is never lost. The dossier keeps using the flat list. Pure, testable.
/// </summary>
public static class DetailGroups
{
    internal static readonly (string Title, string[] Labels)[] Map =
    [
        ("IDENTITY",              ["Display Name", "sAMAccountName", "Email", "Enabled", "SID", "When Created", "Account Expires", "Distinguished Name"]),
        ("LOGON & PASSWORD",      ["Last Logon (replicated, ±14 d)", "Last Logon (this DC)", "Password Last Set", "Password Age",
                                   "Password Never Expires", "Password Not Required"]),
        ("KERBEROS & PRIVILEGES", ["Pre-Auth Not Required (AS-REP)", "Kerberoastable", "SPNs", "Delegation", "adminCount", "UAC Flags"]),
        ("ORGANISATION",          ["OU", "Department", "Title", "Manager", "Description"]),
    ];

    // identifiers people copy into PowerShell/LDAP tools: monospaced
    private static readonly HashSet<string> MonoLabels = ["sAMAccountName", "SID", "Distinguished Name", "SPNs", "UAC Flags"];

    public static List<DetailGroup> Build(IReadOnlyList<DetailRow> rows)
    {
        var groups = Map.Select(g => new DetailGroup(g.Title, [])).ToList();
        var other  = new DetailGroup("OTHER", []);
        foreach (var row in rows)
        {
            var index = Array.FindIndex(Map, g => g.Labels.Contains(row.Label));
            (index < 0 ? other : groups[index]).Items.Add(Item(row));
        }
        // keep the order of the map inside each group
        foreach (var (g, m) in groups.Zip(Map))
            g.Items.Sort((a, b) => Array.IndexOf(m.Labels, a.Label).CompareTo(Array.IndexOf(m.Labels, b.Label)));
        if (other.Items.Count > 0) groups.Add(other);
        return groups.Where(g => g.Items.Count > 0).ToList();
    }

    private static DetailItem Item(DetailRow r) => r.Label switch
    {
        // manager: readable name first, the DN below it (copyable, monospaced)
        "Manager" when r.Value.StartsWith("CN=", StringComparison.OrdinalIgnoreCase)
            => new(r.Label, CommonName(r.Value), r.Warn, false, r.Value),
        _   => new(r.Label, r.Value, r.Warn, MonoLabels.Contains(r.Label)),
    };

    /// <summary>The CN of a DN ("CN=Wolf\, Greta,OU=…" → "Wolf, Greta"); the DN itself if it has none.</summary>
    public static string CommonName(string dn)
    {
        if (!dn.StartsWith("CN=", StringComparison.OrdinalIgnoreCase)) return dn;
        var sb = new System.Text.StringBuilder();
        for (var i = 3; i < dn.Length; i++)
        {
            if (dn[i] == '\\' && i + 1 < dn.Length) { sb.Append(dn[++i]); continue; }
            if (dn[i] == ',') break;
            sb.Append(dn[i]);
        }
        return sb.Length == 0 ? dn : sb.ToString();
    }
}
