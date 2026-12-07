using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export.Reports;
using DirHealth.Desktop.Core.Services;

namespace DirHealth.Desktop.ViewModels;

public partial class MainViewModel : BaseViewModel
{
    public DashboardViewModel       Dashboard       { get; }
    public FindingsViewModel        Findings        { get; }
    public SettingsViewModel        Settings        { get; }
    public AdSearchViewModel        AdSearch        { get; }
    public ComputerBrowserViewModel ComputerBrowser { get; }
    public UserBrowserViewModel     UserBrowser     { get; }
    public OuBrowserViewModel       OuBrowser       { get; }
    public GroupManagerViewModel    GroupManager    { get; }
    public PasswordReportViewModel  PasswordReport  { get; }
    public DomainAdminsViewModel      DomainAdmins      { get; }
    public DcInventoryViewModel       DcInventory       { get; }
    public PrivilegedGroupsViewModel  PrivilegedGroups  { get; }
    public DomainTrustViewModel       DomainTrust       { get; }
    public TimelineViewModel          Timeline          { get; }
    public GpoBrowserViewModel        GpoBrowser        { get; }
    public DataQualityViewModel       DataQuality       { get; }

    [ObservableProperty] private BaseViewModel _currentView;
    [ObservableProperty] private bool          _showScoreDropAlert;
    [ObservableProperty] private string        _scoreDropMessage = "";
    [ObservableProperty] private bool          _showUpdateBanner;
    [ObservableProperty] private string        _updateVersion = "";
    [ObservableProperty] private bool          _isDownloadingUpdate;
    [ObservableProperty] private int           _downloadProgress;

    public string UpdateButtonText => IsDownloadingUpdate
        ? (DownloadProgress > 0 ? $"Downloading {DownloadProgress}%" : "Downloading…")
        : "Update now";

    partial void OnIsDownloadingUpdateChanged(bool value) => OnPropertyChanged(nameof(UpdateButtonText));
    partial void OnDownloadProgressChanged(int value)    => OnPropertyChanged(nameof(UpdateButtonText));

    private string  _updateDownloadUrl = "";
    private bool    _updateHasDirectDownload;
    private long    _updateFileSize;
    private string? _updateExpectedSha256;

    /// <summary>Title bar version — <see cref="Core.AppInfo.Version"/>, the same value Settings and the update check use (polish P2).</summary>
    public string AppVersion      { get; } = Core.AppInfo.Version;
    /// <summary>Sidebar badge: open (not acknowledged) findings only — S9-8, A6 fixed in S14-6.</summary>
    public int    FindingsCount   => Findings.OpenFindingsCount;
    public string CurrentViewName => _currentView?.GetType().Name ?? "";

    partial void OnCurrentViewChanged(BaseViewModel value) => OnPropertyChanged(nameof(CurrentViewName));

    // ── Shell (R2, design review §3.2) ─────────────────────────────────────────
    // Title bar: domain + data freshness, global search (Ctrl+K), global "Run scan".
    // Status bar: what is happening now (left) and how long ago the data was read (right).

    /// <summary>Text of the search box in the title bar; Enter runs it in AD Search.</summary>
    [ObservableProperty] private string _globalSearchText = "";

    /// <summary>A scan is running — the title bar's "Run scan" is disabled and says so.</summary>
    public bool   IsScanning   => Dashboard.IsBusy;
    public string RunScanLabel => IsScanning ? "Scanning…" : "Run scan";

    /// <summary>Title bar: "Data from 2026-12-06 14:03" (ISO, like the reports) or "No scan yet".</summary>
    public string DataFromText => DataFrom(Dashboard.LastScanTime);

    /// <summary>Status bar, left: the dashboard's status, without repeating the scan time the title bar shows.</summary>
    public string ShellStatus  => ShellStatusFor(Dashboard.StatusMessage, Dashboard.StatusIsCachedNotice, Dashboard.FindingsCount);

    /// <summary>LastScanTime is stored as "dd.MM.yyyy HH:mm:ss" (ScanCache format); shown as ISO date.</summary>
    internal static string DataFrom(string? lastScanTime)
    {
        if (string.IsNullOrWhiteSpace(lastScanTime) || lastScanTime == "Never") return "No scan yet";
        return DateTime.TryParseExact(lastScanTime, "dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture,
                                      DateTimeStyles.None, out var at)
            ? $"Data from {at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}"
            : $"Data from {lastScanTime}";
    }

    /// <summary>
    /// While the dashboard's status is still its cached-results notice (it says so explicitly via
    /// <see cref="DashboardViewModel.StatusIsCachedNotice"/> — no longer by a "Last scan:" text prefix),
    /// the status bar says what it means instead of repeating the scan time the title bar shows.
    /// Anything else (scanning, complete, failed, export) passes through unchanged.
    /// </summary>
    internal static string ShellStatusFor(string? status, bool isCachedNotice, int findingsCount)
    {
        if (string.IsNullOrWhiteSpace(status)) return "Ready";
        return isCachedNotice
            ? $"Showing cached results — {ReportText.Count(findingsCount, "finding")}. Run a scan for live data."
            : status;
    }

    public MainViewModel(
        DashboardViewModel dashboard,
        FindingsViewModel findings,
        SettingsViewModel settings,
        AdSearchViewModel adSearch,
        ComputerBrowserViewModel computerBrowser,
        UserBrowserViewModel userBrowser,
        OuBrowserViewModel ouBrowser,
        GroupManagerViewModel groupManager,
        PasswordReportViewModel passwordReport,
        DomainAdminsViewModel domainAdmins,
        DcInventoryViewModel dcInventory,
        PrivilegedGroupsViewModel privilegedGroups,
        DomainTrustViewModel domainTrust,
        TimelineViewModel timeline,
        GpoBrowserViewModel gpoBrowser,
        DataQualityViewModel dataQuality)
    {
        Dashboard       = dashboard;
        Findings        = findings;
        Settings        = settings;
        AdSearch        = adSearch;
        ComputerBrowser = computerBrowser;
        UserBrowser     = userBrowser;
        OuBrowser       = ouBrowser;
        GroupManager    = groupManager;
        PasswordReport  = passwordReport;
        DomainAdmins     = domainAdmins;
        DcInventory      = dcInventory;
        PrivilegedGroups = privilegedGroups;
        DomainTrust      = domainTrust;
        Timeline         = timeline;
        GpoBrowser       = gpoBrowser;
        DataQuality      = dataQuality;
        _currentView    = dashboard;

        Dashboard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.Findings))
                Findings.LoadFindings(Dashboard.Findings, Dashboard.ComplianceScore);
            if (e.PropertyName == nameof(DashboardViewModel.ComplianceScore))
                Findings.Score = Dashboard.ComplianceScore;
        };

        // R2: the shell mirrors the dashboard's scan state (title bar, status bar, global Run scan)
        Dashboard.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DashboardViewModel.IsBusy):
                    OnPropertyChanged(nameof(IsScanning));
                    OnPropertyChanged(nameof(RunScanLabel));
                    RunScanCommand.NotifyCanExecuteChanged();
                    break;
                case nameof(DashboardViewModel.LastScanTime):
                    OnPropertyChanged(nameof(DataFromText));
                    break;
                case nameof(DashboardViewModel.StatusMessage):
                case nameof(DashboardViewModel.FindingsCount):
                    OnPropertyChanged(nameof(ShellStatus));
                    break;
            }
        };

        Findings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FindingsViewModel.OpenFindingsCount))
                OnPropertyChanged(nameof(FindingsCount));
        };

        if (Dashboard.Findings.Count > 0)
            Findings.LoadFindings(Dashboard.Findings, Dashboard.ComplianceScore);

        // S17: exceptions change the displayed score; the card shows "+X points if fixed"
        Findings.PointsFor          = category => Dashboard.ScoreResult?.PointsFor(category) ?? 0;
        Findings.ExceptionsChanged += () => Dashboard.RecomputeScore();
        // S21-4: the findings-tab PDF shows the whole scan's score and check results
        Findings.ReportContext      = () => new FindingsReportContext(Dashboard.ConnectedDomain, Dashboard.ScoreResult, Dashboard.ComplianceScore, Dashboard.Checks);
        Dashboard.PropertyChanged  += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.ScoreResult)) Findings.RefreshPoints();
        };

        // S16-2: double-click on an affected object opens it in the search detail (S15-2)
        Findings.NavigateToObject = obj =>
        {
            CurrentView = AdSearch;
            _ = AdSearch.OpenDetailAsync(new AdSearchResult
            {
                Name              = obj.Name,
                DistinguishedName = obj.DistinguishedName,
                ObjectType        = obj.Type switch
                {
                    AffectedObjectType.Computer => AdObjectType.Computer,
                    AffectedObjectType.Group    => AdObjectType.Group,
                    _                           => AdObjectType.User,
                },
            });
        };

        // Integration wave 1: a severity tile opens Findings filtered to that severity (R3 tiles → R4
        // filter); a click on a category or a finding resets the filter, else the target could be hidden.
        Dashboard.NavigateToSeverity = severity =>
        {
            Findings.LoadFindings(Dashboard.Findings, Dashboard.ComplianceScore);
            Findings.ShowSeverity(Enum.TryParse<FindingSeverity>(severity, ignoreCase: true, out var s) ? s : null);
            CurrentView = Findings;
        };

        Dashboard.NavigateToCategory = category =>
        {
            Findings.SeverityFilter  = "All";
            Findings.FilterText      = "";
            Findings.SelectedFinding = null;
            Findings.LoadFindings(Dashboard.Findings, Dashboard.ComplianceScore);
            CurrentView = Findings;
            var match = Findings.Findings.FirstOrDefault(f => f.Category == category);
            if (match is not null) Findings.SelectedFinding = match;
        };

        Dashboard.NavigateToFinding = finding =>
        {
            Findings.SeverityFilter  = "All";
            Findings.FilterText      = "";
            Findings.SelectedFinding = null;
            Findings.LoadFindings(Dashboard.Findings, Dashboard.ComplianceScore);
            CurrentView              = Findings;
            Findings.SelectedFinding = finding;
        };

        Dashboard.OnScoreDrop = (previous, current) =>
        {
            ScoreDropMessage   = $"Score dropped from {previous} to {current} since last scan.";
            ShowScoreDropAlert = true;
        };

        Settings.OnCredentialsSaved = () =>
        {
            UserBrowser.InvalidateCache();
            ComputerBrowser.InvalidateCache();
            GroupManager.InvalidateCache();
        };
    }

    [RelayCommand] public void ShowDashboard()  => CurrentView = Dashboard;
    [RelayCommand] public void ShowFindings()   => CurrentView = Findings;
    [RelayCommand] public void ShowAdSearch()   => CurrentView = AdSearch;

    [RelayCommand]
    public void ShowSettings()
    {
        Settings.SelectedSection = "Connection";
        CurrentView = Settings;
    }

    [RelayCommand]
    public async Task ShowComputerBrowserAsync()
    {
        CurrentView = ComputerBrowser;
        await ComputerBrowser.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowUserBrowserAsync()
    {
        CurrentView = UserBrowser;
        await UserBrowser.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowOuBrowserAsync()
    {
        CurrentView = OuBrowser;
        await OuBrowser.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowGroupManagerAsync()
    {
        CurrentView = GroupManager;
        await GroupManager.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowPasswordReportAsync()
    {
        CurrentView = PasswordReport;
        await PasswordReport.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowDomainAdminsAsync()
    {
        CurrentView = DomainAdmins;
        await DomainAdmins.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowDcInventoryAsync()
    {
        CurrentView = DcInventory;
        await DcInventory.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowPrivilegedGroupsAsync()
    {
        CurrentView = PrivilegedGroups;
        await PrivilegedGroups.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowDomainTrustAsync()
    {
        CurrentView = DomainTrust;
        await DomainTrust.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowTimelineAsync()
    {
        CurrentView = Timeline;
        await Timeline.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowGpoBrowserAsync()
    {
        CurrentView = GpoBrowser;
        await GpoBrowser.LoadAsync();
    }

    [RelayCommand]
    public async Task ShowDataQualityAsync()
    {
        CurrentView = DataQuality;
        await DataQuality.LoadAsync();
    }

    /// <summary>
    /// Global "Run scan" (title bar, F5): runs the dashboard's own scan command — the scan logic
    /// stays in DashboardViewModel. Disabled while a scan runs, wherever it was started.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunScan))]
    public Task RunScanAsync() => Dashboard.RunScanCommand.ExecuteAsync(null);

    private bool CanRunScan() => !Dashboard.IsBusy;

    /// <summary>
    /// Global search (title bar, Ctrl+K then Enter): opens AD Search and runs the term there with
    /// the existing search logic. Always the name search (prefixes user:/group:/computer:/ou: work) —
    /// a term from the title bar is never passed on as a raw LDAP filter, even if AD Search was
    /// left in LDAP mode. An empty box just opens AD Search.
    /// </summary>
    [RelayCommand]
    public async Task GlobalSearchAsync()
    {
        var term = GlobalSearchText.Trim();
        CurrentView = AdSearch;
        if (term.Length == 0) return;
        AdSearch.SelectedMode = AdSearch.Modes.First(m => m.Mode == SearchMode.Name);
        AdSearch.Query        = term;
        GlobalSearchText      = "";
        await AdSearch.SearchCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    public void DismissScoreAlert() => ShowScoreDropAlert = false;

    [RelayCommand]
    public void DismissUpdateBanner() => ShowUpdateBanner = false;

    [RelayCommand]
    public async Task DownloadAndInstallUpdateAsync()
    {
        if (string.IsNullOrEmpty(_updateDownloadUrl)) return;
        if (!_updateHasDirectDownload)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_updateDownloadUrl) { UseShellExecute = true });
            return;
        }
        IsDownloadingUpdate = true;
        DownloadProgress    = 0;
        try
        {
            if (!Uri.TryCreate(_updateDownloadUrl, UriKind.Absolute, out var uri) ||
                (uri.Host != "github.com" && uri.Host != "objects.githubusercontent.com") ||
                uri.Scheme != Uri.UriSchemeHttps)
            {
                ScoreDropMessage    = "Update failed: unexpected download host.";
                ShowScoreDropAlert  = true;
                IsDownloadingUpdate = false;
                return;
            }
            var tmp = Path.Combine(Path.GetTempPath(), $"DirHealth-Setup-{Guid.NewGuid():N}.exe");
            using var http = new System.Net.Http.HttpClient();
            using var response = await http.GetAsync(_updateDownloadUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var total = _updateFileSize > 0 ? _updateFileSize
                      : response.Content.Headers.ContentLength ?? -1;
            using (var src  = await response.Content.ReadAsStreamAsync())
            using (var dest = File.Create(tmp))
            {
                var buf = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await src.ReadAsync(buf)) > 0)
                {
                    await dest.WriteAsync(buf.AsMemory(0, read));
                    downloaded += read;
                    if (total > 0)
                        DownloadProgress = (int)(downloaded * 100 / total);
                }
            } // file handle closed here before verifying and starting installer
            if (string.IsNullOrEmpty(_updateExpectedSha256))
            {
                try { File.Delete(tmp); } catch { }
                ScoreDropMessage    = "Update aborted: no integrity checksum in release. Download manually from GitHub Releases.";
                ShowScoreDropAlert  = true;
                IsDownloadingUpdate = false;
                return;
            }
            using var fs = File.OpenRead(tmp);
            var actualHash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            if (actualHash != _updateExpectedSha256)
            {
                try { File.Delete(tmp); } catch { }
                ScoreDropMessage    = "Update aborted: integrity check failed. Download manually from GitHub Releases.";
                ShowScoreDropAlert  = true;
                IsDownloadingUpdate = false;
                return;
            }
            System.Diagnostics.Process.Start(tmp, "/SILENT /CLOSEAPPLICATIONS");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            ScoreDropMessage    = $"Update failed: {ex.Message}";
            ShowScoreDropAlert  = true;
            IsDownloadingUpdate = false;
        }
    }

    public void SetUpdateAvailable(UpdateInfo info)
    {
        _updateDownloadUrl       = info.DownloadUrl;
        _updateHasDirectDownload = info.HasDirectDownload;
        _updateFileSize          = info.FileSize;
        _updateExpectedSha256    = info.ExpectedSha256;
        UpdateVersion            = info.Version;
        ShowUpdateBanner         = true;
    }
}
