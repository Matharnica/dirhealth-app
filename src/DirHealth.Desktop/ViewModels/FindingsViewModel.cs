using System.Collections;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using DirHealth.Desktop.Core.Export.Reports;
using DirHealth.Desktop.Core.Services;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.ViewModels.Tables;

namespace DirHealth.Desktop.ViewModels;

/// <summary>What the findings-tab PDF needs from the whole scan (S21-4): set by the main VM from the dashboard.</summary>
public record FindingsReportContext(string Domain, ScoreResult? Score, int StoredScore, IReadOnlyList<CheckResult> Checks);

/// <summary>
/// One row of the findings list (R4, design review H2): the finding plus what the row shows — short
/// title (full title as tooltip), severity chip, number of objects, "+N pts" and the exception state.
/// One instance per finding for the lifetime of a scan result, so the list keeps its selection when
/// the filter or the sort order changes.
/// </summary>
public sealed class FindingListItem : ObservableObject
{
    private readonly Func<AdFinding, int> _points;

    public FindingListItem(AdFinding finding, Func<AdFinding, int> points)
    {
        Finding = finding;
        _points = points;
    }

    public AdFinding Finding { get; }

    /// <summary>Short title from the catalog; the finding's own title for a rule the catalog does not know.</summary>
    public string ShortTitle => FindingTitles.Short(Finding);
    public string Title      => Finding.Title;
    public string RuleId     => Finding.RuleId;
    public FindingSeverity Severity => Finding.Severity;
    public string SeverityText => Finding.Severity.ToString();
    public Tone   SeverityTone => FindingsViewModel.ToneOf(Finding.Severity);
    public int    Count     => Finding.Count;
    public string CountText => Finding.Count == 1 ? "1 object" : $"{Finding.Count} objects";
    public int    Points    => _points(Finding);
    public string PointsText => Points > 0 ? $"+{Points} pts" : "";

    /// <summary>"Excepted" when every object is excepted, "N excepted" when some are, else empty.</summary>
    public string ExceptionText
    {
        get
        {
            if (Finding.IsAcknowledged) return "Excepted";
            var n = Finding.Objects.Count(o => o.IsExcepted);
            return n > 0 ? $"{n} excepted" : "";
        }
    }

    /// <summary>Re-reads points and exception state (after an exception change or a new score).</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Points));
        OnPropertyChanged(nameof(PointsText));
        OnPropertyChanged(nameof(ExceptionText));
    }
}

/// <summary>The texts of the finding card without repeats (R4, design review H3): each text is shown
/// once, in the first place it would appear (title → observation → what → why). Same rule as the PDF
/// card: the scan's observation is left out when it equals "what" or "why".</summary>
public record FindingCardText(string Observation, string What, string Why)
{
    public static FindingCardText Compose(string? title, string? description, string? what, string? why)
    {
        static string N(string? t) => (t ?? "").Trim();
        var shown = new List<string>();
        string Once(string t)
        {
            if (t.Length == 0 || shown.Any(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase))) return "";
            shown.Add(t);
            return t;
        }
        Once(N(title));
        var observation = string.Equals(N(description), N(what), StringComparison.OrdinalIgnoreCase)
                       || string.Equals(N(description), N(why), StringComparison.OrdinalIgnoreCase)
            ? "" : Once(N(description));
        var w = Once(N(what));
        var y = Once(N(why));
        return new FindingCardText(observation, w, y);
    }
}

public partial class FindingsViewModel : BaseViewModel, INotifyDataErrorInfo
{
    private readonly AcknowledgeStore _legacy;      // read-only hints from v2.9 (ADR 0001)
    private readonly ExceptionStore   _exceptions;  // per-object exceptions (ADR 0001)
    private readonly CsvExporter      _csvExporter = new();

    [ObservableProperty] private List<AdFinding> _findings = [];
    [ObservableProperty] private AdFinding?      _selectedFinding;
    [ObservableProperty] private string          _filterText     = "";
    [ObservableProperty] private string          _severityFilter = "All";
    [ObservableProperty] private string          _acknowledgeNote = "";
    [ObservableProperty] private bool            _showAcknowledged = false;
    [ObservableProperty] private int             _score;

    // ── R4: sort and group the list ──────────────────────────────────────────
    public const string SortSeverity = "Severity";
    public const string SortPoints   = "Points if fixed";
    public const string SortCount    = "Affected objects";

    /// <summary>Sort orders of the list. Severity is the default (most severe first).</summary>
    public List<string> SortOptions { get; } = [SortSeverity, SortPoints, SortCount];
    [ObservableProperty] private string _sortBy = SortSeverity;
    /// <summary>Groups the list under one header per severity (the view adds the group description).</summary>
    [ObservableProperty] private bool   _groupBySeverity;

    private Dictionary<AdFinding, FindingListItem> _items = new(ReferenceEqualityComparer.Instance);

    // ── S17-2: per-object exceptions ─────────────────────────────────────────
    [ObservableProperty] private string   _exceptionReason = "";
    [ObservableProperty] private DateTime _exceptionExpiry = DateTime.Today.AddDays(ExceptionStore.DefaultDays);
    [ObservableProperty] private bool     _hideExceptions;

    /// <summary>
    /// The exception form under the objects table is folded away until "Add exception…" (polish P2,
    /// re-review NM4/H3): the fix follows the objects directly. Closes after a saved exception, on
    /// "Cancel" and when another finding is selected.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExceptionOpener))]
    private bool _showExceptionForm;

    /// <summary>"Add exception…" is shown while the form is closed.</summary>
    public bool ShowExceptionOpener => !ShowExceptionForm;

    // ── polish P2 (NM4): the objects table is as tall as its rows, up to a maximum, then it scrolls ──
    /// <summary>Rows shown before the table scrolls.</summary>
    public const int ObjectsTableMaxRows = 10;
    /// <summary>Approximate DataTable metrics (count line, column header, one row, horizontal scroll bar).</summary>
    internal const double TableCountLine = 24, TableHeader = 34, TableRow = 30, TableScrollBar = 18;

    /// <summary>Height of the affected-objects table for <paramref name="rows"/> visible rows: at least one
    /// row (the empty table keeps its header), at most <see cref="ObjectsTableMaxRows"/>.</summary>
    public static double TableHeightFor(int rows) =>
        TableCountLine + TableHeader + Math.Clamp(rows, 1, ObjectsTableMaxRows) * TableRow + TableScrollBar;

    public double ObjectsTableHeight => TableHeightFor(ObjectsTable.FilteredCount);

    /// <summary>Raised after an exception was added or removed — the dashboard recomputes the score.</summary>
    public event Action? ExceptionsChanged;

    /// <summary>"+X points if fixed" per category (set by the main VM from the dashboard's score, S17-4).</summary>
    public Func<string, int>? PointsFor { get; set; }

    public int SelectedPoints => SelectedFinding is { } f ? PointsFor?.Invoke(f.Category) ?? 0 : 0;

    /// <summary>Note of a pre-v2.10 category acknowledgement — shown as a hint only (ADR 0001).</summary>
    public string LegacyNote => SelectedFinding is { } f && _legacy.Legacy(f.Category) is { } e
        ? $"Acknowledged before v2.10 ({e.AcknowledgedAt:yyyy-MM-dd}): \"{e.Note}\". Acknowledgements no longer hide findings — add an exception per object instead."
        : "";

    partial void OnHideExceptionsChanged(bool value) => ObjectsTable.SetFilter(value ? o => !o.IsExcepted : null);

    /// <summary>A4 (S19-6): Critical is a filter option — several checks report Critical.</summary>
    public List<string> SeverityOptions { get; } = ["All", "Critical", "High", "Medium", "Low"];

    /// <summary>Affected objects of the selected finding as the shared table (S16-2).</summary>
    public TableViewModel<AffectedObject> ObjectsTable { get; } = new("Affected Objects", ViewColumns.AffectedObjects)
    {
        Dn  = o => string.IsNullOrEmpty(o.DistinguishedName) ? null : o.DistinguishedName,
        Sid = o => string.IsNullOrEmpty(o.Sid) ? null : o.Sid,
        Sam = o => o.Type == AffectedObjectType.User ? o.Name : null,
    };

    /// <summary>Opens an object's detail (set by the main VM: switches to the search detail, S15-2).</summary>
    public Action<AffectedObject>? NavigateToObject { get; set; }

    public FindingRule? SelectedRule => SelectedFinding?.Rule;

    public FindingsViewModel(ExceptionStore? exceptions = null, AcknowledgeStore? legacy = null)
    {
        _exceptions = exceptions ?? new ExceptionStore();
        _legacy     = legacy ?? new AcknowledgeStore();
        if (_exceptions.LoadError is { } err) StatusMessage = err;
        ObjectsTable.Activated        += row => { if (row is AffectedObject o) OpenObject(o); };
        ObjectsTable.SelectionChanged += _ =>
        {
            AddExceptionCommand.NotifyCanExecuteChanged();
            RemoveExceptionCommand.NotifyCanExecuteChanged();
            OpenExceptionFormCommand.NotifyCanExecuteChanged();
        };
        ObjectsTable.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObjectsTable.FilteredCount)) OnPropertyChanged(nameof(ObjectsTableHeight));
        };
        ObjectsTable.MutedPath = nameof(AffectedObject.IsExcepted);
    }

    /// <summary>Findings not acknowledged — drives the sidebar badge (S9-8; A6 fix in S14-6).</summary>
    public int OpenFindingsCount => CountOpen(Findings);

    public static int CountOpen(IEnumerable<AdFinding> findings) => findings.Count(f => !f.IsAcknowledged);

    public List<AdFinding> FilteredFindings
    {
        get
        {
            var list = Findings.AsEnumerable();
            if (!ShowAcknowledged)
                list = list.Where(f => !f.IsAcknowledged);
            if (SeverityFilter != "All")
                list = list.Where(f => f.Severity.ToString() == SeverityFilter);
            if (!string.IsNullOrWhiteSpace(FilterText))
            {
                var text = FilterText.Trim();
                list = list.Where(f =>
                    f.Title.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    f.Category.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    f.RuleId.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    (f.Rule?.ShortTitle ?? "").Contains(text, StringComparison.OrdinalIgnoreCase));
            }
            return Order(list, SortBy, GroupBySeverity, PointsOf).ToList();
        }
    }

    /// <summary>
    /// List order (R4). Severity: Critical → Low, then alphabetical (severity enum is Low..Critical
    /// ascending). Points / objects: largest first, then severity, then title. Grouped: severity first,
    /// so every group appears once, with the chosen order inside the group.
    /// </summary>
    public static IEnumerable<AdFinding> Order(IEnumerable<AdFinding> findings, string sortBy, bool groupBySeverity,
                                               Func<AdFinding, int> points)
    {
        var ordered = groupBySeverity ? findings.OrderByDescending(f => f.Severity) : findings.OrderBy(_ => 0);
        ordered = sortBy switch
        {
            SortPoints => ordered.ThenByDescending(points).ThenByDescending(f => f.Severity),
            SortCount  => ordered.ThenByDescending(f => f.Count).ThenByDescending(f => f.Severity),
            _          => ordered.ThenByDescending(f => f.Severity),
        };
        return ordered.ThenBy(f => f.Title);
    }

    /// <summary>"+X points if fixed" of a finding (0 without a score).</summary>
    public int PointsOf(AdFinding f) => PointsFor?.Invoke(f.Category) ?? 0;

    /// <summary>Rows of the list, in the order of <see cref="FilteredFindings"/>.</summary>
    public List<FindingListItem> FindingItems => FilteredFindings.Select(ItemFor).ToList();

    private FindingListItem ItemFor(AdFinding f)
    {
        if (!_items.TryGetValue(f, out var item)) _items[f] = item = new FindingListItem(f, PointsOf);
        return item;
    }

    /// <summary>Selected row of the list — the same selection as <see cref="SelectedFinding"/>.</summary>
    public FindingListItem? SelectedFindingItem
    {
        get => SelectedFinding is { } f ? ItemFor(f) : null;
        set { if (!ReferenceEquals(value?.Finding, SelectedFinding)) SelectedFinding = value?.Finding; }
    }

    /// <summary>
    /// Shows the list filtered to one severity (null = all), search cleared, nothing selected — for the
    /// dashboard's severity tiles (R3). Load the findings first (<see cref="LoadFindings"/>).
    /// </summary>
    public void ShowSeverity(FindingSeverity? severity)
    {
        FilterText      = "";
        SelectedFinding = null;
        SeverityFilter  = severity?.ToString() ?? "All";
    }

    /// <summary>Chip colour of a severity (SeverityPalette via the tone tokens).</summary>
    public static Tone ToneOf(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Critical => Tone.Critical,
        FindingSeverity.High     => Tone.High,
        FindingSeverity.Medium   => Tone.Medium,
        _                        => Tone.Low,
    };

    /// <summary>The list changed (filter, sort, data, exceptions): notify everything that depends on it.</summary>
    private void ListChanged()
    {
        OnPropertyChanged(nameof(FilteredFindings));
        OnPropertyChanged(nameof(FindingItems));
        OnPropertyChanged(nameof(OpenFindingsCount));
        OnPropertyChanged(nameof(ListSummary));
        ExportCsvCommand.NotifyCanExecuteChanged();
        ExportPdfCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Line under the page title: how many findings the list shows.</summary>
    public string ListSummary
    {
        get
        {
            if (Findings.Count == 0) return "No findings loaded — run a scan from the dashboard.";
            var shown    = FilteredFindings.Count;
            var excepted = Findings.Count(f => f.IsAcknowledged);
            var text     = shown == Findings.Count ? $"{shown} findings" : $"{shown} of {Findings.Count} findings shown";
            return excepted > 0 ? $"{text} · {excepted} fully excepted" : text;
        }
    }

    partial void OnSortByChanged(string value) => ListChanged();
    partial void OnGroupBySeverityChanged(bool value) => ListChanged();

    // ── R4: card texts without repeats ───────────────────────────────────────
    private FindingCardText Card => FindingCardText.Compose(SelectedFinding?.Title, SelectedFinding?.Description,
                                                            SelectedRule?.What, SelectedRule?.Why);
    /// <summary>The scan's own description of the finding, unless it repeats the title, "what" or "why".</summary>
    public string CardObservation => Card.Observation;
    /// <summary>The rule's "what is it", unless it repeats the title or the observation.</summary>
    public string CardWhat => Card.What;
    /// <summary>The rule's "why it matters", unless it repeats an earlier text.</summary>
    public string CardWhy => Card.Why;
    public string SelectedSeverityText => SelectedFinding?.Severity.ToString() ?? "";
    public Tone   SelectedSeverityTone => SelectedFinding is { } f ? ToneOf(f.Severity) : Tone.Neutral;

    partial void OnFilterTextChanged(string value) => ListChanged();

    partial void OnSeverityFilterChanged(string value) => ListChanged();

    partial void OnShowAcknowledgedChanged(bool value) => ListChanged();

    partial void OnSelectedFindingChanged(AdFinding? value)
    {
        ObjectsTable.SetRows(value?.Objects ?? []);
        if (HideExceptions) ObjectsTable.SetFilter(o => !o.IsExcepted);
        ObjectsTable.FilterDescription = () => $"finding={value?.RuleId} {value?.Category}";
        OnPropertyChanged(nameof(SelectedRule));
        OnPropertyChanged(nameof(SelectedPoints));
        OnPropertyChanged(nameof(LegacyNote));
        OnPropertyChanged(nameof(SelectedFindingItem));
        OnPropertyChanged(nameof(CardObservation));
        OnPropertyChanged(nameof(CardWhat));
        OnPropertyChanged(nameof(CardWhy));
        OnPropertyChanged(nameof(SelectedSeverityText));
        OnPropertyChanged(nameof(SelectedSeverityTone));
        SetInputErrors("", "");
        ShowExceptionForm = false;
        AddExceptionCommand.NotifyCanExecuteChanged();
        RemoveExceptionCommand.NotifyCanExecuteChanged();
        OpenExceptionFormCommand.NotifyCanExecuteChanged();
        CopyFixCommand.NotifyCanExecuteChanged();
        CopyRevertCommand.NotifyCanExecuteChanged();
        // A8 (S14-6): the list binds SelectedItem straight to SelectedFinding, so the
        // SelectFinding command never runs on a click — load the saved note here instead.
        AcknowledgeNote = value?.AcknowledgeNote ?? "";
        OnPropertyChanged(nameof(SelectedFindingIsAcknowledged));
    }

    public bool SelectedFindingIsAcknowledged => SelectedFinding?.IsAcknowledged ?? false;

    partial void OnFindingsChanged(List<AdFinding> value)
    {
        _items = new(ReferenceEqualityComparer.Instance);   // rows belong to one scan result
        ListChanged();
    }

    public void LoadFindings(List<AdFinding> findings, int score = 0)
    {
        foreach (var f in findings)
            f.AcknowledgeNote = _legacy.Legacy(f.Category)?.Note ?? "";
        _exceptions.Apply(findings, DateTime.UtcNow);   // sets IsAcknowledged = all objects excepted
        Findings = findings;
        Score    = score;
        SelectedFinding = null;
    }

    [RelayCommand]
    public void OpenUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    [RelayCommand]
    public void ClearSelection() => SelectedFinding = null;

    // ── S16-3 fix block: display + copy only. DirHealth never runs these commands. ──
    private bool HasRule() => SelectedRule is not null;

    [RelayCommand(CanExecute = nameof(HasRule))]
    public void CopyFix() => CopyScript(SelectedRule?.Fix, "Fix");

    [RelayCommand(CanExecute = nameof(HasRule))]
    public void CopyRevert() => CopyScript(SelectedRule?.Revert, "Undo");

    private void CopyScript(string? script, string what)
    {
        if (string.IsNullOrEmpty(script)) return;
        try
        {
            TableViewModel.SetClipboardText(script);
            StatusMessage = $"{what} command copied — review it, then run it yourself (it starts with -WhatIf).";
        }
        catch (Exception ex) { StatusMessage = $"Copy failed: {ex.Message}"; }
    }

    /// <summary>Double-click on an affected object opens its detail (S16-2 → S15-2).</summary>
    public void OpenObject(AffectedObject obj)
    {
        if (obj.Type is AffectedObjectType.User or AffectedObjectType.Computer or AffectedObjectType.Group
            && !string.IsNullOrEmpty(obj.DistinguishedName) && NavigateToObject is not null)
            NavigateToObject(obj);
        else
            StatusMessage = string.IsNullOrEmpty(obj.DistinguishedName)
                ? $"No directory path stored for {obj.Name} (scan predates S16) — run a new scan or use Copy."
                : $"{obj.Name} has no detail view.";
    }

    [RelayCommand]
    public void SelectFinding(AdFinding? finding)
    {
        SelectedFinding = finding;
        AcknowledgeNote = finding?.AcknowledgeNote ?? "";
    }

    // ── S17-2: add / remove an exception for the selected object ───────────────
    private AffectedObject? SelectedObject => ObjectsTable.Selected;

    private bool CanAddException() => SelectedObject is not null && SelectedRule is not null;
    private bool CanRemoveException() => SelectedObject is { Exception: not ExceptionState.None };

    [RelayCommand(CanExecute = nameof(CanAddException))]
    public void AddException()
    {
        if (SelectedObject is not { } obj || SelectedRule is not { } rule) return;
        var key = ExceptionKey.For(rule, obj);
        if (key is null)
        {
            StatusMessage = $"{obj.Name} has no SID in this scan (scan from an older DirHealth) — run a new scan, then add the exception.";
            return;
        }
        var now     = DateTime.UtcNow;
        var expires = DateTime.SpecifyKind(ExceptionExpiry.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Local).ToUniversalTime();
        if (ExceptionStore.Validate(ExceptionReason, expires, now) is { } invalid)
        {
            StatusMessage = invalid;
            // R4: the field at fault shows the error state (input.error) with the message under it
            if (string.IsNullOrWhiteSpace(ExceptionReason)) SetInputErrors(invalid, "");
            else                                            SetInputErrors("", invalid);
            return;
        }
        SetInputErrors("", "");
        try
        {
            _exceptions.Add(rule.RuleId, key, obj.Name, ExceptionReason, expires,
                            $"{Environment.UserDomainName}\\{Environment.UserName}", now);
            StatusMessage   = $"Exception added for {obj.Name} until {ExceptionExpiry:yyyy-MM-dd}.";
            ExceptionReason = "";
            ShowExceptionForm = false;
            AfterExceptionChange();
        }
        catch (Exception ex) { StatusMessage = $"Could not save the exception: {ex.Message}"; }
    }

    /// <summary>"Add exception…": unfolds the form for the selected object (polish P2).</summary>
    [RelayCommand(CanExecute = nameof(CanAddException))]
    public void OpenExceptionForm() => ShowExceptionForm = true;

    /// <summary>"Cancel" in the form: folds it away and drops the half-typed reason and its errors.</summary>
    [RelayCommand]
    public void CancelExceptionForm()
    {
        ShowExceptionForm = false;
        ExceptionReason   = "";
        SetInputErrors("", "");
    }

    [RelayCommand(CanExecute = nameof(CanRemoveException))]
    public void RemoveException()
    {
        if (SelectedObject is not { } obj || SelectedRule is not { } rule || ExceptionKey.For(rule, obj) is not { } key) return;
        try
        {
            if (_exceptions.Remove(rule.RuleId, key)) StatusMessage = $"Exception for {obj.Name} removed.";
            AfterExceptionChange();
        }
        catch (Exception ex) { StatusMessage = $"Could not save: {ex.Message}"; }
    }

    private void AfterExceptionChange()
    {
        _exceptions.Apply(Findings, DateTime.UtcNow);
        ObjectsTable.SetRows(SelectedFinding?.Objects ?? []);    // rows show the new state
        foreach (var item in _items.Values) item.Refresh();
        ListChanged();
        OnPropertyChanged(nameof(SelectedFindingIsAcknowledged));
        ExceptionsChanged?.Invoke();
        OnPropertyChanged(nameof(SelectedPoints));
    }

    /// <summary>Call after the dashboard recomputed the score so the card's "+X" refreshes.</summary>
    public void RefreshPoints()
    {
        OnPropertyChanged(nameof(SelectedPoints));
        foreach (var item in _items.Values) item.Refresh();
        if (SortBy == SortPoints) ListChanged();
    }

    // ── R4: input errors of the exception form (INotifyDataErrorInfo → Validation.HasError → input.error) ──
    private string _reasonError = "", _expiryError = "";

    /// <summary>Why the reason was rejected (empty when fine). Set only by an attempt to add.</summary>
    public string ExceptionReasonError => _reasonError;
    /// <summary>Why the expiry date was rejected (empty when fine).</summary>
    public string ExceptionExpiryError => _expiryError;

    public bool HasErrors => _reasonError.Length > 0 || _expiryError.Length > 0;
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public IEnumerable GetErrors(string? propertyName) => propertyName switch
    {
        nameof(ExceptionReason) when _reasonError.Length > 0 => new[] { _reasonError },
        nameof(ExceptionExpiry) when _expiryError.Length > 0 => new[] { _expiryError },
        _ => Array.Empty<string>(),
    };

    private void SetInputErrors(string reason, string expiry)
    {
        var changed = false;
        if (_reasonError != reason)
        {
            _reasonError = reason;
            changed = true;
            OnPropertyChanged(nameof(ExceptionReasonError));
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(ExceptionReason)));
        }
        if (_expiryError != expiry)
        {
            _expiryError = expiry;
            changed = true;
            OnPropertyChanged(nameof(ExceptionExpiryError));
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(ExceptionExpiry)));
        }
        if (changed) OnPropertyChanged(nameof(HasErrors));
    }

    // Typing a reason or picking another date clears that field's error.
    partial void OnExceptionReasonChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) SetInputErrors("", _expiryError);
    }

    partial void OnExceptionExpiryChanged(DateTime value) => SetInputErrors(_reasonError, "");

    [RelayCommand(CanExecute = nameof(HasFilteredFindings))]
    public void ExportCsv()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName   = $"DirHealth-Findings-{DateTime.Now:yyyyMMdd}",
            DefaultExt = ".csv",
            Filter     = "CSV files|*.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _csvExporter.ExportFindings(FilteredFindings, dlg.FileName);
                // Paket 3 F-08: every export gets its .meta.txt (SHA-256, who/where/when)
                ExportMetadata.WriteFor(dlg.FileName, ExportMetadata.SafeContext(ExportContextProvider, ReportContext?.Invoke().Domain ?? ""),
                    "Findings (CSV)", FilterScopeText, FilteredFindings.Count);
                StatusMessage = $"Exported: {System.IO.Path.GetFileName(dlg.FileName)} (+ .meta.txt)";
            }
            catch (Exception ex) { StatusMessage = $"Export failed: {ex.Message}"; }
        }
    }

    // ── S21-4: findings-tab PDF through the report engine (ReportBuilder → ReportPdfRenderer) ──

    /// <summary>Score and check results of the whole scan (set by the main VM). Null → the PDF has no
    /// score breakdown and lists every rule without a result as "Failed" — never as "Passed".</summary>
    public Func<FindingsReportContext>? ReportContext { get; set; }

    /// <summary>Domain, queried DC and user for the .meta.txt of the findings exports (set at startup from the
    /// scanner). Null or failing → "unknown" — the export itself still succeeds.</summary>
    public Func<ExportContext>? ExportContextProvider { get; set; }

    /// <summary>Report options dialog; replaced in tests. Same dialog as the dashboard report.</summary>
    public static Func<ReportOptions?> AskReportOptions { get; set; } = () => DashboardViewModel.AskReportOptions();

    /// <summary>PDF save dialog; replaced in tests.</summary>
    public static Func<string, string?> PickReportPath { get; set; } = name => DashboardViewModel.PickReportPath(name);

    /// <summary>The current filter in words — printed on the PDF so a reader knows it is a selection.</summary>
    public string FilterScopeText
    {
        get
        {
            var parts = new List<string>();
            if (SeverityFilter != "All") parts.Add($"severity = {SeverityFilter}");
            if (!string.IsNullOrWhiteSpace(FilterText)) parts.Add($"text contains \"{FilterText.Trim()}\"");
            if (!ShowAcknowledged && Findings.Any(f => f.IsAcknowledged)) parts.Add("fully excepted findings hidden");
            var shown = $"{FilteredFindings.Count} of {Findings.Count} findings";
            return parts.Count == 0 ? $"all findings ({shown})" : $"{string.Join(" · ", parts)} ({shown})";
        }
    }

    /// <summary>The report model for the current filter selection (pure inputs, testable).</summary>
    public ReportModel BuildReportModel(ReportOptions options, DateTime nowLocal)
    {
        var ctx = ReportContext?.Invoke();
        var input = new ReportInput(
            Domain: ctx?.Domain ?? "", Findings: FilteredFindings,
            Score: ctx?.Score, StoredScore: ctx?.StoredScore ?? Score, Checks: ctx?.Checks ?? [],
            Exceptions: _exceptions.All, Diff: null, ScoreDelta: null,
            InactiveUsers: [], ExpiringPasswords: [], DomainAdmins: [],
            CreatedLocal: nowLocal, Version: ExportMetadata.AppVersion);
        return ReportBuilder.Build(input, options with { FilterScope = FilterScopeText });
    }

    [RelayCommand(CanExecute = nameof(HasFilteredFindings))]
    public async Task ExportPdfAsync()
    {
        var options = AskReportOptions();
        if (options is null) return;
        var path = PickReportPath($"DirHealth-Findings-{DateTime.Now:yyyyMMdd}");
        if (path is null) return;
        try
        {
            var model = BuildReportModel(options, DateTime.Now);
            await Task.Run(() => ReportPdfRenderer.Render(model, path));
            // Backlog: the DC used to be "unknown" — it now comes from the scanner like every other export.
            var ctx = ExportMetadata.SafeContext(ExportContextProvider, model.Domain);
            ExportMetadata.WriteFor(path, options.RedactUserNames ? ExportMetadata.Redacted(ctx) : ctx,
                $"Findings report ({options.Kind})",
                (model.FilterScope ?? "") + (options.RedactUserNames ? " · user names redacted" : ""), FilteredFindings.Count);
            StatusMessage = $"Exported: {System.IO.Path.GetFileName(path)} (+ .meta.txt)";
        }
        catch (Exception ex) { StatusMessage = $"Export failed: {ex.Message}"; }
    }

    private bool HasFilteredFindings() => FilteredFindings.Count > 0;
}
