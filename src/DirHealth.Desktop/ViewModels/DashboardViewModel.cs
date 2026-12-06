using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;
using DirHealth.Desktop.Core.Export.Reports;
using DirHealth.Desktop.Core.Services;
using DirHealth.Desktop.Core.Storage;

namespace DirHealth.Desktop.ViewModels;

public partial class DashboardViewModel : BaseViewModel
{
    private readonly AdScanner _scanner;
    private readonly ScoreHistoryStore _historyStore;
    private readonly ScanCacheStore _cacheStore = new();
    private readonly ExceptionStore _exceptions;
    private ScanTotals? _totals;
    private int _cachedFormulaVersion = ScoreModel.FormulaVersion;

    private List<AdUser> _cachedInactiveUsers     = [];
    private List<AdUser> _cachedExpiringPasswords = [];
    private List<string> _cachedDomainAdmins      = [];
    private bool         _liveScanCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScoreRating), nameof(ScoreValueText), nameof(ScoreFraction))]
    private int _complianceScore;
    [ObservableProperty] private int    _findingsCount;
    [ObservableProperty] private int    _inactiveUsersCount;
    [ObservableProperty] private int    _passwordIssuesCount;
    [ObservableProperty] private int    _groupIssuesCount;
    [ObservableProperty] private string _connectedDomain = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportFullReportCommand), nameof(ExportWorklistCommand),
                                nameof(ExportWorkbookCommand), nameof(ExportScanJsonCommand))]
    [NotifyPropertyChangedFor(nameof(IsFirstRun), nameof(ScoreRating), nameof(ScoreValueText), nameof(ScoreFraction),
                              nameof(ScoreNote), nameof(ScoreExtraNote), nameof(LastScanIso), nameof(DataAgeText))]
    private string _lastScanTime = "Never";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortedFindings), nameof(CriticalCount), nameof(HighCount), nameof(MediumCount), nameof(LowCount),
                              nameof(FixFirst), nameof(DiffRows), nameof(DiffNew), nameof(DiffChanged), nameof(DiffResolved), nameof(SeverityTiles))]
    private List<AdFinding> _findings = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiffRows), nameof(DiffNew), nameof(DiffChanged), nameof(DiffResolved), nameof(DiffSummary), nameof(DiffScoreText))]
    private ScanDiff? _lastDiff;
    [ObservableProperty] private bool _hasDiff;

    /// <summary>Status of every check in the last scan (S16-4).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckSummary), nameof(FailedChecks), nameof(HasFailedChecks), nameof(FailedChecksNote),
                              nameof(FailedChecksTitle), nameof(FailedChecksDetail), nameof(ScoreMayBeLowerText))]
    private List<CheckResult> _checks = [];

    public List<CheckResult> FailedChecks => Checks.Where(c => c.Status == CheckStatus.Failed).ToList();
    public bool HasFailedChecks => FailedChecks.Count > 0;

    /// <summary>"16 passed · 3 found · 1 failed · 0 not applicable" — empty before the first S16 scan.</summary>
    public string CheckSummary => Checks.Count == 0 ? "" : Summarize(Checks);

    /// <summary>Note when checks failed: they found nothing because they did not look, so the score is only an upper bound (ADR 0002).</summary>
    public string FailedChecksNote => HasFailedChecks
        ? $"{ReportText.Count(FailedChecks.Count, "check")} could not run, so their issues are missing from the findings. The score may be too high until they run."
        : "";

    public static string Summarize(IEnumerable<CheckResult> checks)
    {
        var list = checks.ToList();
        int N(CheckStatus s) => list.Count(c => c.Status == s);
        return $"{N(CheckStatus.Passed)} passed · {N(CheckStatus.Found)} found · {N(CheckStatus.Failed)} failed · {N(CheckStatus.NotApplicable)} not applicable";
    }

    public Action<string>?    NavigateToCategory { get; set; }
    public Action<AdFinding>? NavigateToFinding  { get; set; }
    public IReadOnlyList<ScoreEntry> ScoreHistory => _historyStore.Entries;
    public Action<int, int>? OnScoreDrop { get; set; }

    public bool IsFirstRun => LastScanTime == "Never";

    public string ScoreTrendText
    {
        get
        {
            if (ScoreHistory.Count < 2) return "";
            if (!ScoreHistoryStore.Comparable(ScoreHistory)) return "new score model";
            var delta = ScoreHistory[^1].Score - ScoreHistory[^2].Score;
            return delta > 0 ? $"▲ +{delta}" : delta < 0 ? $"▼ {delta}" : "= no change";
        }
    }

    public bool ScoreTrendIsPositive => ScoreHistoryStore.Comparable(ScoreHistory) && ScoreHistory[^1].Score > ScoreHistory[^2].Score;
    public bool ScoreTrendIsNegative => ScoreHistoryStore.Comparable(ScoreHistory) && ScoreHistory[^1].Score < ScoreHistory[^2].Score;

    // ── Score v2 (ADR 0002), recomputed from raw scan data + exceptions ────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScoreDisplay), nameof(ScoreCoverageText), nameof(ScoreBreakdown), nameof(ScoreNote),
                              nameof(ScoreBreakdownTop), nameof(ScoreBreakdownMore), nameof(FixFirst), nameof(ScoreRating),
                              nameof(ScoreValueText), nameof(ScoreFraction), nameof(ScoreMayBeLower), nameof(ScoreMayBeLowerText),
                              nameof(ScoreExtraNote))]
    private ScoreResult? _scoreResult;

    /// <summary>"74", "≤ 74" (some checks failed) or "n/a"; old caches show their stored number.</summary>
    public string ScoreDisplay => ScoreResult?.Display ?? ComplianceScore.ToString();
    public string ScoreCoverageText => ScoreResult?.CoverageText ?? "";
    /// <summary>Per-rule "+X if fixed", largest first (S17-4 dashboard breakdown).</summary>
    public List<RuleScore> ScoreBreakdown => BreakdownOf(ScoreResult);

    public static List<RuleScore> BreakdownOf(ScoreResult? r) =>
        r?.Rules.Where(x => x.PointsIfFixed > 0).OrderByDescending(x => x.PointsIfFixed).ThenBy(x => x.RuleId).ToList() ?? [];

    /// <summary>How many breakdown rows the dashboard shows (G2): the list was unbounded and pushed
    /// "Last scan" and the status out of the left column.</summary>
    public const int BreakdownRows = 5;

    /// <summary>The largest <see cref="BreakdownRows"/> entries of <see cref="ScoreBreakdown"/>.</summary>
    public List<RuleScore> ScoreBreakdownTop => ScoreBreakdown.Take(BreakdownRows).ToList();

    /// <summary>"+ 3 more rules in Findings" when the breakdown is cut, else empty.</summary>
    public string ScoreBreakdownMore => MoreText(ScoreBreakdown.Count);

    public static string MoreText(int total) => total > BreakdownRows
        ? $"+ {total - BreakdownRows} more rule{(total - BreakdownRows == 1 ? "" : "s")} in Findings"
        : "";

    // ── Dashboard order and severity tiles (G3) ───────────────────────────────

    /// <summary>The findings as the dashboard lists them: most severe first, then most objects.</summary>
    public List<AdFinding> SortedFindings => SortBySeverity(Findings);

    /// <summary>Critical → High → Medium → Low, then by affected count (largest first), then title.
    /// The scanner returns findings in query order (inactive users first), not by risk.</summary>
    public static List<AdFinding> SortBySeverity(IEnumerable<AdFinding> findings) =>
        findings.OrderByDescending(f => f.Severity)   // enum is Low..Critical ascending
                .ThenByDescending(f => f.Count)
                .ThenBy(f => f.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();

    /// <summary>Open findings (not fully covered by exceptions) per severity — the dashboard tiles.</summary>
    public int CriticalCount => CountOpen(Findings, FindingSeverity.Critical);
    public int HighCount     => CountOpen(Findings, FindingSeverity.High);
    public int MediumCount   => CountOpen(Findings, FindingSeverity.Medium);
    public int LowCount      => CountOpen(Findings, FindingSeverity.Low);

    public static int CountOpen(IEnumerable<AdFinding> findings, FindingSeverity severity) =>
        findings.Count(f => f.Severity == severity && !f.IsAcknowledged);

    // ── R3 dashboard (design review §3.3): presentation only, derived from data already loaded ──

    /// <summary>Time of the last scan as ISO date for the header tooltip ("2026-12-06 09:14"); the stored
    /// text stays in its cache format.</summary>
    public string LastScanIso => IsoScanTime(LastScanTime);

    public static string IsoScanTime(string lastScanTime) =>
        DateTime.TryParseExact(lastScanTime, "dd.MM.yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                               System.Globalization.DateTimeStyles.None, out var t)
            ? "Last scan: " + t.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : lastScanTime == "Never" ? "No scan yet" : lastScanTime;

    /// <summary>Page header line (integration wave 1): "Data from 14 min ago" or "No scan yet". The status
    /// text lives in the shell's status bar only — repeating it here showed it twice (and for a cached scan
    /// the scan time three times).</summary>
    public string DataAgeText => DataAgeFor(LastScanTime);

    public static string DataAgeFor(string lastScanTime) =>
        string.IsNullOrWhiteSpace(lastScanTime) || lastScanTime == "Never"
            ? "No scan yet"
            : "Data from " + new RelativeScanTimeConverter().Convert(lastScanTime, typeof(string), null!,
                                                                     System.Globalization.CultureInfo.InvariantCulture);

    // ── Cached results (integration wave 1) ─────────────────────────────────
    // The shell used to recognise the cache notice by the prefix "Last scan:" of StatusMessage — that would
    // break silently as soon as the text changed; the dashboard now says it explicitly.

    private string? _cachedNotice;

    /// <summary>True while <see cref="BaseViewModel.StatusMessage"/> is still the notice set when cached
    /// results were loaded — any later status (scan, export, error) replaces it and this turns false.</summary>
    public bool StatusIsCachedNotice => _cachedNotice is not null && StatusMessage == _cachedNotice;

    /// <summary>Shows the cached-results notice and marks it as such (used by LoadCachedResults).</summary>
    internal void ShowCachedNotice(string notice)
    {
        _cachedNotice = notice;
        StatusMessage = notice;
    }

    /// <summary>Opens Findings filtered to one severity ("Critical", "High", "Medium", "Low"); set by the shell.</summary>
    public Action<string>? NavigateToSeverity { get; set; }

    /// <summary>One word for the score, same thresholds as the PDF ring (≥80 / ≥60).</summary>
    public static string RatingFor(int score) => score >= 80 ? "Good" : score >= 60 ? "Fair" : "Poor";

    /// <summary>"Good" / "Fair" / "Poor"; empty before the first scan and when no score could be computed.</summary>
    public string ScoreRating => IsFirstRun || ScoreResult is { Available: false } ? "" : RatingFor(ComplianceScore);

    /// <summary>The number inside the ring — without "≤" (the "may be lower" line says that in words).</summary>
    public string ScoreValueText => IsFirstRun ? "—" : ScoreResult is { Available: false } ? "n/a" : ComplianceScore.ToString();

    /// <summary>How full the ring is, 0..1.</summary>
    public double ScoreFraction => IsFirstRun || ScoreResult is { Available: false } ? 0 : Math.Clamp(ComplianceScore, 0, 100) / 100.0;

    /// <summary>Failed checks: the score is an upper bound (ADR 0002).</summary>
    public bool ScoreMayBeLower => ScoreResult is { IsUpperBound: true };

    /// <summary>
    /// The upper-bound line under the score. Empty while the failed-checks banner is shown: the banner
    /// already says it, and the hint appears once per view (polish P2, re-review H7). It stays for an
    /// upper bound without a failed-check list (old cache), where nothing else says it.
    /// </summary>
    public string ScoreMayBeLowerText => HasFailedChecks ? "" : MayBeLowerText(ScoreMayBeLower, FailedChecks.Count);

    /// <summary><see cref="ScoreNote"/> without the upper-bound case, which <see cref="ScoreMayBeLowerText"/> already says.</summary>
    public string ScoreExtraNote => ScoreMayBeLower ? "" : ScoreNote;

    /// <summary>Tooltip of the export button: why it is disabled, or what the left part does (M1).</summary>
    public string ExportHint => _liveScanCompleted
        ? "Full report as PDF — the arrow lists the work list, workbook and scan JSON"
        : "Run a scan first — exports use the data of a live scan";

    public static string MayBeLowerText(bool upperBound, int failed) => !upperBound ? ""
        : failed > 0 ? $"May be lower — {ReportText.Count(failed, "check")} could not run."
        : "May be lower — some checks could not run.";

    /// <summary>Tooltip of the "may be lower" line: why a failed check caps the score from above.</summary>
    public string UpperBoundExplanation =>
        "A check that could not run found nothing, because it did not look. When it runs again it can only " +
        "lower the score, never raise it, so the number shown is the best case.";

    /// <summary>Change against the previous scan, e.g. "▼ −4 since last scan"; empty with less than two scans.</summary>
    public string ScoreDeltaText => DeltaTextFor(ScoreHistory);

    public static string DeltaTextFor(IReadOnlyList<ScoreEntry> history)
    {
        if (history.Count < 2) return "";
        if (!ScoreHistoryStore.Comparable(history)) return "New score formula — not comparable";
        var d = history[^1].Score - history[^2].Score;
        return d > 0 ? $"▲ +{d} since last scan" : d < 0 ? $"▼ −{-d} since last scan" : "No change since last scan";
    }

    // Failed checks: one banner (Kind = Failed), the per-check lines on demand
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailedChecksActionText))]
    private bool _showFailedCheckDetails;

    public string FailedChecksTitle => FailedTitleFor(FailedChecks.Count);

    public static string FailedTitleFor(int failed) => failed == 0 ? ""
        : $"{ReportText.Count(failed, "check")} could not run — the score may be lower.";

    /// <summary>Why it matters, in one sentence; "Show checks" lists <see cref="FailedChecks"/> with their reasons below.</summary>
    public string FailedChecksDetail => HasFailedChecks
        ? "Their issues are missing from the findings until they run again. This is not a finding."
        : "";

    /// <summary>The four severity tiles (K2, N4): open findings per severity, Critical first.</summary>
    public List<SeverityTileItem> SeverityTiles =>
    [
        new("Critical", CriticalCount, Tone.Critical, "Open findings rated Critical — fix these first. Click to list only these."),
        new("High",     HighCount,     Tone.High,     "Open findings rated High. Click to list only these."),
        new("Medium",   MediumCount,   Tone.Medium,   "Open findings rated Medium. Click to list only these."),
        new("Low",      LowCount,      Tone.Low,      "Open findings rated Low — hygiene topics. Click to list only these."),
    ];

    public string FailedChecksActionText => ShowFailedCheckDetails ? "Hide checks" : "Show checks";

    /// <summary>"Fix first": every finding, largest score gain first (R3). Rows without points
    /// (old cache, fully excepted) follow by severity, so nothing drops off the dashboard.</summary>
    public List<FixFirstRow> FixFirst => FixFirstOf(Findings, ScoreResult);

    public static List<FixFirstRow> FixFirstOf(IEnumerable<AdFinding> findings, ScoreResult? score) =>
        findings.Select(f => new FixFirstRow(f, f.IsAcknowledged ? 0 : score?.PointsFor(f.Category) ?? 0))
                .OrderBy(r => r.Finding.IsAcknowledged)
                .ThenByDescending(r => r.Points)
                .ThenByDescending(r => r.Finding.Severity)
                .ThenByDescending(r => r.Finding.Count)
                .ThenBy(r => r.Finding.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();

    /// <summary>Changes since the last scan as one list: new, then changed, then resolved (M12).</summary>
    public List<DiffRow> DiffRows => DiffRowsOf(LastDiff, Findings);

    public static List<DiffRow> DiffRowsOf(ScanDiff? diff, IReadOnlyList<AdFinding> current)
    {
        if (diff is null) return [];
        AdFinding? Open(AdFinding f) => current.FirstOrDefault(c => c.Category == f.Category);
        return
        [
            .. diff.NewFindings.Select(f => new DiffRow("New", Tone.Warn, FindingTitles.Short(f), "", Tone.Neutral, Open(f), f.Title)),
            .. diff.ChangedFindings.Select(c => new DiffRow("Changed", Tone.Info, FindingTitles.Short(c.Finding),
                   c.Delta > 0 ? $"+{ReportText.Count(c.Delta, "object")}" : $"−{ReportText.Count(-c.Delta, "object")}",
                   c.Delta > 0 ? Tone.Warn : Tone.Ok, Open(c.Finding), c.Finding.Title)),
            .. diff.ResolvedFindings.Select(f => new DiffRow("Resolved", Tone.Ok, FindingTitles.Short(f), "", Tone.Neutral, null, f.Title)),
        ];
    }

    /// <summary>The three groups of the diff card (M12: New · Changed · Resolved).</summary>
    public List<DiffRow> DiffNew      => DiffRows.Where(r => r.Kind == "New").ToList();
    public List<DiffRow> DiffChanged  => DiffRows.Where(r => r.Kind == "Changed").ToList();
    public List<DiffRow> DiffResolved => DiffRows.Where(r => r.Kind == "Resolved").ToList();

    /// <summary>The diff card shows one summary line; the rows open on demand (design review §3.3).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiffActionText))]
    private bool _showDiffDetails;

    public string DiffActionText => ShowDiffDetails ? "Hide details" : "Details";

    [RelayCommand]
    public void ToggleDiff() => ShowDiffDetails = !ShowDiffDetails;

    /// <summary>"New 2 · Changed 2 · Resolved 1".</summary>
    public string DiffSummary => LastDiff is null ? ""
        : $"New {LastDiff.NewFindings.Count} · Changed {LastDiff.ChangedFindings.Count} · Resolved {LastDiff.ResolvedFindings.Count}";

    /// <summary>Score change of the diff; "not comparable" across a formula change (ADR 0002).</summary>
    public string DiffScoreText => DiffScoreTextFor(LastDiff);

    public static string DiffScoreTextFor(ScanDiff? diff) => diff is null ? ""
        : !diff.ScoreComparable ? "Score: new formula — not comparable"
        : diff.ScoreDelta > 0 ? $"Score ▲ +{diff.ScoreDelta}"
        : diff.ScoreDelta < 0 ? $"Score ▼ −{-diff.ScoreDelta}"
        : "Score unchanged";

    /// <summary>
    /// One-time release notice (S19): shown after the first scan with a new score formula — i.e. while
    /// the last two history entries use different formulas — and gone after the next scan.
    /// </summary>
    public string ScoreModelNotice => ModelNoticeFor(ScoreHistory);

    public static string ModelNoticeFor(IReadOnlyList<ScoreEntry> history) => history.Count >= 2 && !ScoreHistoryStore.Comparable(history)
        ? "This version checks more and scores differently (new checks, exploitable issues weigh more). " +
          "Your score changed without any change in your Active Directory — compare from the next scan on."
        : "";

    public string ScoreNote => NoteFor(ScoreResult, LastScanTime);

    public static string NoteFor(ScoreResult? r, string lastScanTime) => r is null && lastScanTime != "Never"
        ? "Score from an older DirHealth version — run a scan to use the new score model."
        : r is { Available: false } ? "Too many checks failed to compute a score."
        : r is { IsUpperBound: true } ? "Upper bound: failed checks could only lower it."
        : "";

    /// <summary>Recomputes the displayed score after a scan or when exceptions change (ADR 0001/0002).</summary>
    public void RecomputeScore()
    {
        _exceptions.Apply(Findings, DateTime.UtcNow);
        // exceptions change which findings are open — the severity tiles count only open ones
        OnPropertyChanged(nameof(CriticalCount));
        OnPropertyChanged(nameof(HighCount));
        OnPropertyChanged(nameof(MediumCount));
        OnPropertyChanged(nameof(LowCount));
        OnPropertyChanged(nameof(FixFirst));
        OnPropertyChanged(nameof(SeverityTiles));
        if (_totals is null || _cachedFormulaVersion != ScoreModel.FormulaVersion)
        {
            ScoreResult = null;   // old cache: keep its stored number, say so
            return;
        }
        ScoreResult     = ScoreModel.Compute(FindingCatalog.All, Findings, Checks, _totals);
        ComplianceScore = ScoreResult.Score;
    }

    public DashboardViewModel(AdScanner scanner, ExceptionStore? exceptions = null, ScoreHistoryStore? history = null)
    {
        _scanner      = scanner;
        _exceptions   = exceptions ?? new ExceptionStore();
        _historyStore = history ?? new ScoreHistoryStore();
        LoadCachedResults();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(IsBusy)) return;
            ExportFullReportCommand.NotifyCanExecuteChanged();
            ExportWorklistCommand.NotifyCanExecuteChanged();
            ExportWorkbookCommand.NotifyCanExecuteChanged();
            ExportScanJsonCommand.NotifyCanExecuteChanged();
        };

        var refreshTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(60)
        };
        refreshTimer.Tick += (_, _) =>
        {
            if (LastScanTime != "Never")
            {
                OnPropertyChanged(nameof(LastScanTime));
                OnPropertyChanged(nameof(DataAgeText));
            }
        };
        refreshTimer.Start();
    }

    private void LoadCachedResults()
    {
        ConnectedDomain = _scanner.DomainName;
        var cache = _cacheStore.Load();
        if (cache is null) return;

        Findings            = cache.Findings;
        ComplianceScore     = cache.ComplianceScore;
        FindingsCount       = cache.FindingsCount;
        InactiveUsersCount  = cache.InactiveUsersCount;
        PasswordIssuesCount = cache.PasswordIssuesCount;
        GroupIssuesCount    = cache.GroupIssuesCount;
        LastScanTime        = cache.LastScanTime;
        Checks              = cache.Checks ?? [];
        _totals               = cache.Totals;
        _cachedFormulaVersion = cache.FormulaVersion;
        RecomputeScore();
        ShowCachedNotice($"Last scan: {cache.LastScanTime} — {ReportText.Count(cache.FindingsCount, "finding")}");
    }

    [RelayCommand]
    public void OpenCategory(string category) => NavigateToCategory?.Invoke(category);

    [RelayCommand]
    public void OpenFinding(AdFinding finding) => NavigateToFinding?.Invoke(finding);

    /// <summary>Severity tile click (R3): opens Findings filtered to this severity. The shell wires
    /// <see cref="NavigateToSeverity"/>; until it does, the click opens the unfiltered list as before.</summary>
    [RelayCommand]
    public void OpenSeverity(string severity)
    {
        if (NavigateToSeverity is not null) NavigateToSeverity(severity);
        else NavigateToCategory?.Invoke("");
    }

    /// <summary>"Show checks" in the failed-checks banner: shows or hides one line per failed check.</summary>
    [RelayCommand]
    public void ToggleFailedChecks() => ShowFailedCheckDetails = !ShowFailedCheckDetails;

    [RelayCommand]
    public async Task RunScanAsync()
    {
        IsBusy = true;
        _cachedNotice = null;
        StatusMessage = "Scanning Active Directory…";
        try
        {
            var previousCache = _cacheStore.Load();

            var result          = await _scanner.RunCompleteScanAsync();
            Findings            = result.Findings;
            ComplianceScore     = result.Score;
            Checks              = result.Checks;
            _totals               = result.Totals;
            _cachedFormulaVersion = ScoreModel.FormulaVersion;
            RecomputeScore();
            FindingsCount       = Findings.Count;
            InactiveUsersCount  = Findings.FirstOrDefault(f => f.Category == "InactiveUsers")?.Count ?? 0;
            PasswordIssuesCount = Findings.Where(f => f.Category is "PasswordNeverExpires" or "ExpiredPasswords").Sum(f => f.Count);
            GroupIssuesCount    = Findings.Where(f => f.Category is "EmptyGroups" or "SingleMemberGroups").Sum(f => f.Count);
            LastScanTime        = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss");
            ConnectedDomain     = _scanner.DomainName;
            // failed checks: the dashboard banner says it once (polish P2) — not the status bar as well
            StatusMessage       = $"Scan complete — {ReportText.Count(FindingsCount, "finding")}";

            _cachedInactiveUsers     = result.InactiveUsers;
            _cachedExpiringPasswords = result.ExpiringPasswords;
            _cachedDomainAdmins      = result.DomainAdmins;
            _liveScanCompleted       = true;
            OnPropertyChanged(nameof(ExportHint));

            var newCache = new ScanCache
            {
                Findings            = Findings,
                ComplianceScore     = ComplianceScore,
                FindingsCount       = FindingsCount,
                InactiveUsersCount  = InactiveUsersCount,
                PasswordIssuesCount = PasswordIssuesCount,
                GroupIssuesCount    = GroupIssuesCount,
                LastScanTime        = LastScanTime,
                Checks              = Checks,
                Totals              = _totals,
                FormulaVersion      = ScoreModel.FormulaVersion,
            };

            if (previousCache != null)
            {
                LastDiff = ScanDiffCalculator.Calculate(previousCache, newCache);
                HasDiff  = LastDiff.HasChanges;
            }

            _cacheStore.Save(newCache);

            var previous = _historyStore.PreviousComparableScore(ScoreModel.FormulaVersion);
            _historyStore.Add(ComplianceScore, ScoreModel.FormulaVersion);
            OnPropertyChanged(nameof(ScoreHistory));
            OnPropertyChanged(nameof(ScoreTrendText));
            OnPropertyChanged(nameof(ScoreTrendIsPositive));
            OnPropertyChanged(nameof(ScoreTrendIsNegative));
            OnPropertyChanged(nameof(ScoreDeltaText));
            OnPropertyChanged(nameof(ScoreModelNotice));
            if (previous.HasValue && ComplianceScore < previous.Value)
                OnScoreDrop?.Invoke(previous.Value, ComplianceScore);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasScanData))]
    public async Task ExportFullReportAsync()
    {
        // S18-1/S18-4: Summary or Full, optionally with redacted user names
        var options = AskReportOptions();
        if (options is null) return;
        var path = PickReportPath($"DirHealth-{(options.Kind == ReportKind.Summary ? "Summary" : "FullReport")}-{DateTime.Now:yyyyMMdd}");
        if (path is null) return;

        IsBusy = true;
        StatusMessage = "Building report…";
        try
        {
            var ctx   = SafeExportContext();
            var model = BuildReportModel(options, DateTime.Now, ctx.DomainController);
            await Task.Run(() => ReportPdfRenderer.Render(model, path));
            // Paket 3: a redacted report's side-car does not name who ran it (F-04); rows = findings in the
            // report, also for the summary, whose detail list is empty (F-09)
            ExportMetadata.WriteFor(path, options.RedactUserNames ? ExportMetadata.Redacted(ctx) : ctx, $"Report ({options.Kind})",
                options.RedactUserNames ? "user names redacted" : "", model.CategoryOverview.Rows.Count);
            StatusMessage = $"Report saved: {System.IO.Path.GetFileName(path)} (+ .meta.txt)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Export dialog hook; replaced in tests.</summary>
    public static Func<ReportOptions?> AskReportOptions { get; set; } = () =>
    {
        var dlg = new Views.Dashboard.ReportExportDialog { Owner = System.Windows.Application.Current?.MainWindow };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    };

    /// <summary>PDF save dialog hook; replaced in tests.</summary>
    public static Func<string, string?> PickReportPath { get; set; } = name =>
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name, DefaultExt = ".pdf", Filter = "PDF files|*.pdf" };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    };

    // ── S22: exports for work and audit (worklist, workbook, JSON) ─────────────

    /// <summary>Save dialog hook for the S22 exports (suggested name, filter, default extension); replaced in tests.</summary>
    public static Func<string, string, string, string?> PickExportPath { get; set; } = (name, filter, ext) =>
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name, DefaultExt = ext, Filter = filter };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    };

    /// <summary>Runs one export off the UI thread with the shared busy/status/error handling (S22).</summary>
    private async Task RunExportAsync(string what, string path, Func<Core.Export.ExportContext, string> write)
    {
        IsBusy = true;
        StatusMessage = $"Exporting {what}…";
        try
        {
            _exceptions.Apply(Findings, DateTime.UtcNow);   // exception state per object (ADR 0001)
            var ctx = SafeExportContext();
            var done = await Task.Run(() => write(ctx));
            StatusMessage = $"{done}: {System.IO.Path.GetFileName(path)} (+ .meta.txt)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>S22-5: one row per rule × object, as CSV or Excel (chosen by the file type in the dialog).</summary>
    [RelayCommand(CanExecute = nameof(HasScanData))]
    public async Task ExportWorklistAsync()
    {
        var path = PickExportPath($"DirHealth-Worklist-{DateTime.Now:yyyyMMdd}", "CSV files|*.csv|Excel workbook|*.xlsx", ".csv");
        if (path is null) return;
        var findings = Findings.ToList();
        bool xlsx = path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);
        await RunExportAsync("work list", path, ctx =>
        {
            int n = xlsx ? WorklistExporter.ExportXlsx(findings, path, ctx) : WorklistExporter.ExportCsv(findings, path, ctx);
            return $"Work list saved ({ReportText.Count(n, "row")})";
        });
    }

    /// <summary>S22-6: "Summary" + one sheet per finding + "Info".</summary>
    [RelayCommand(CanExecute = nameof(HasScanData))]
    public async Task ExportWorkbookAsync()
    {
        var path = PickExportPath($"DirHealth-Workbook-{DateTime.Now:yyyyMMdd}", "Excel workbook|*.xlsx", ".xlsx");
        if (path is null) return;
        var findings = Findings.ToList();
        var score = ScoreResult;
        await RunExportAsync("workbook", path, ctx =>
        {
            int sheets = WorklistExporter.ExportWorkbook(findings, score, path, ctx);
            return $"Workbook saved ({ReportText.Count(sheets, "sheet")})";
        });
    }

    /// <summary>S22-7: the whole scan as versioned JSON (ADR 0005).</summary>
    [RelayCommand(CanExecute = nameof(HasScanData))]
    public async Task ExportScanJsonAsync()
    {
        var path = PickExportPath($"DirHealth-Scan-{DateTime.Now:yyyyMMdd}", "JSON files|*.json", ".json");
        if (path is null) return;
        var findings = Findings.ToList();
        var checks   = Checks.ToList();
        var score    = ScoreResult;
        var totals   = _totals;
        var scanTime = LastScanTime;
        await RunExportAsync("scan JSON", path, ctx =>
        {
            var input = new ScanJsonInput(findings, checks, score, totals, ctx.Domain, ctx.DomainController,
                                          scanTime, DateTime.UtcNow, ExportMetadata.AppVersion);
            int n = ScanJsonExporter.Export(input, path, ctx);
            return $"Scan JSON saved ({ReportText.Count(n, "finding")})";
        });
    }

    private Core.Export.ExportContext SafeExportContext()
    {
        try { return _scanner.GetExportContext(); }
        catch { return new Core.Export.ExportContext(ConnectedDomain, "unknown", Environment.UserName); }
    }

    /// <summary>The report model for the current scan (pure inputs, testable).</summary>
    /// <param name="domainController">The DC the scan used, for the scope box on page 1 (Paket 3, V-11); "" = not shown.</param>
    public ReportModel BuildReportModel(ReportOptions options, DateTime nowLocal, string domainController = "")
    {
        int? scoreDelta = ScoreHistoryStore.Comparable(ScoreHistory)
            ? ScoreHistory[^1].Score - ScoreHistory[^2].Score
            : null;   // no delta across a formula change (ADR 0002)
        _exceptions.Apply(Findings, DateTime.UtcNow);
        var input = new ReportInput(
            Domain: string.IsNullOrEmpty(ConnectedDomain) ? _scanner?.DomainName ?? "" : ConnectedDomain,
            Findings: Findings, Score: ScoreResult, StoredScore: ComplianceScore, Checks: Checks,
            Exceptions: _exceptions.All, Diff: LastDiff, ScoreDelta: scoreDelta,
            InactiveUsers: _cachedInactiveUsers, ExpiringPasswords: _cachedExpiringPasswords, DomainAdmins: _cachedDomainAdmins,
            CreatedLocal: nowLocal, Version: ExportMetadata.AppVersion,
            Totals: _totals, DomainController: domainController, ScanTime: LastScanTime, History: ScoreHistory);
        return ReportBuilder.Build(input, options);
    }

    private bool HasScanData() => _liveScanCompleted && !IsBusy;

}

/// <summary>One "Fix first" row on the dashboard (R3): the finding and the points it would give back.</summary>
public record FixFirstRow(AdFinding Finding, int Points)
{
    public string PointsText   => Points > 0 ? $"+{Points} pts" : "";
    public bool   HasPoints    => Points > 0;
    /// <summary>Short title from the catalog (polish P2, NM3); the full title is in <see cref="ToolTipText"/>.</summary>
    public string Title        => FindingTitles.Short(Finding);
    public string ObjectsText  => ReportText.Count(Finding.Count, "object");
    public string SeverityText => Finding.Severity.ToString();
    public Tone   SeverityTone => Finding.Severity switch
    {
        FindingSeverity.Critical => Tone.Critical,
        FindingSeverity.High     => Tone.High,
        FindingSeverity.Medium   => Tone.Medium,
        _                        => Tone.Low,
    };
    /// <summary>Full title (the row shows two lines at most) plus what fixing it is worth.</summary>
    public string ToolTipText => Points > 0
        ? $"{Finding.Title}\n\nFixing it gives back about {Points} point{(Points == 1 ? "" : "s")} of the health score."
        : Finding.IsAcknowledged ? $"{Finding.Title}\n\nAll objects are covered by exceptions."
        : Finding.Title;
}

/// <summary>One severity tile on the dashboard (R3): label, open findings, accent; a click filters Findings.</summary>
public record SeverityTileItem(string Severity, int Count, Tone Accent, string ToolTip)
{
    /// <summary>Accessible name, also how the layout guard finds the tile.</summary>
    public string AccessibleName => $"{Severity} findings";
}

/// <summary>One line of "Changes since last scan" (R3, M12): badge, title, optional delta chip; it opens
/// the finding when the finding is still in the current scan. <see cref="Title"/> is the short title,
/// <see cref="FullTitle"/> the finding's own title for the tooltip (polish P2, NM3).</summary>
public record DiffRow(string Kind, Tone KindTone, string Title, string DeltaText, Tone DeltaTone, AdFinding? Finding,
                      string FullTitle = "")
{
    public string ToolTipText => FullTitle.Length > 0 ? FullTitle : Title;
    public bool CanOpen  => Finding is not null;
    public bool HasDelta => DeltaText.Length > 0;
}
