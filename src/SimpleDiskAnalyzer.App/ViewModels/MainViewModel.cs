using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SimpleDiskAnalyzer.App.Controls;
using SimpleDiskAnalyzer.App.Services;
using SimpleDiskAnalyzer.App.Themes;
using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Layout;
using SimpleDiskAnalyzer.Core.Models;
using SimpleDiskAnalyzer.Core.Scanning;
using SimpleDiskAnalyzer.Core.Snapshots;

namespace SimpleDiskAnalyzer.App.ViewModels;

public enum AppSection
{
    Home,
    Analyzer,
    FileTypes,
    SnapshotDiff
}

public enum AnalyzerViewMode
{
    Split,
    MapOnly,
    ListOnly,
    LargestFiles
}

public enum DiffFilterKind
{
    All,
    Grew,
    Added,
    Shrank,
    Removed
}

public sealed class MainViewModel : ObservableObject
{
    private readonly NtfsMftScanner _scanner = new();
    private readonly DispatcherTimer _snackbarTimer;
    private readonly Stack<FileSystemNode> _backHistory = new();
    private readonly Dictionary<string, ScanResult> _liveScanCache = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _scanCts;
    private ScanResult? _currentScan;
    private ScanResult? _lastLiveScan;
    private FileSystemNode? _liveRootNode;
    private FileSystemNode? _currentDirectory;
    private FileSystemNode? _selectedNode;
    private NodeRowViewModel? _selectedRow;
    private ExtensionStatViewModel? _selectedExtension;
    private IReadOnlyList<FileSystemNode>? _activeOthersNodes;
    private FileSystemNode? _activeOthersParentDirectory;
    private string _activeOthersBannerText = string.Empty;

    private AppSection _activeSection = AppSection.Home;
    private AnalyzerViewMode _viewMode = AnalyzerViewMode.Split;
    private TreemapColorMode _colorMode = TreemapColorMode.SpaceSnifferTonal;
    private int _treemapMaxDepth = 3;
    private bool _showFreeSpace = true;
    private bool _packSmallItems = true;
    private long _driveFreeBytes;
    private int _treemapLayoutVersion;
    private string _searchQuery = string.Empty;
    private bool _isScanning;
    private double _scanProgressPercent;
    private bool _isScanIndeterminate = true;
    private string _statusMessage = "Ready — pick a drive, folder, or snapshot.";
    private string _scanStatsText = string.Empty;
    private string _snackbarMessage = string.Empty;
    private bool _isSnackbarVisible;

    private bool _isDarkMode;
    private AccentSeed _currentAccent = AccentSeed.Violet;

    private ScanResult? _diffBaseline;
    private ScanResult? _diffTarget;
    private SnapshotDiffResult? _diffResult;
    private DiffFilterKind _diffFilter = DiffFilterKind.All;
    private string _diffSearchQuery = string.Empty;
    private bool _diffFoldersOnly;
    private bool _diffFilesOnly;

    public MainViewModel()
    {
        _snackbarTimer = new DispatcherTimer(DispatcherPriority.Background, Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromSeconds(4)
        };
        _snackbarTimer.Tick += (_, _) =>
        {
            _snackbarTimer.Stop();
            IsSnackbarVisible = false;
        };

        RefreshDrivesCommand = new RelayCommand(RefreshDrives);
        BrowseFolderCommand = new RelayCommand(BrowseAndScanFolder);
        RestartAsAdminCommand = new RelayCommand(() => PromptAndRestartAsAdmin(null, askConfirmation: false));
        ScanDriveCommand = new RelayCommand(p =>
        {
            if (p is DriveCardViewModel card)
            {
                _ = StartScanAsync(card.RootPath);
            }
        });
        CancelScanCommand = new RelayCommand(() => _scanCts?.Cancel(), () => IsScanning);
        RescanCommand = new RelayCommand(() =>
        {
            if (_currentScan is not null && !_currentScan.IsSnapshot)
            {
                _ = StartScanAsync(_currentScan.RootPath);
            }
        }, () => HasScan && !IsSnapshotMode && !IsScanning);

        SaveSnapshotCommand = new RelayCommand(() => _ = SaveSnapshotAsync(), () => HasScan && !IsScanning);
        OpenSnapshotCommand = new RelayCommand(() => _ = OpenSnapshotAsync());
        OpenRecentSnapshotCommand = new RelayCommand(p =>
        {
            if (p is RecentSnapshotViewModel recent)
            {
                _ = LoadSnapshotFromPathAsync(recent.FilePath);
            }
        });
        ExportCsvCommand = new RelayCommand(() => _ = ExportCsvAsync(), () => CurrentDirectory is not null);

        NavigateUpCommand = new RelayCommand(NavigateUp, () => CanNavigateUp);
        NavigateBackCommand = new RelayCommand(NavigateBack, () => CanNavigateBack);
        NavigateToBreadcrumbCommand = new RelayCommand(p =>
        {
            if (p is BreadcrumbItem item)
            {
                NavigateToDirectory(item.Node, pushHistory: true);
            }
        });

        IncreaseDepthCommand = new RelayCommand(() => TreemapMaxDepth = Math.Clamp(TreemapMaxDepth + 1, 1, 6));
        DecreaseDepthCommand = new RelayCommand(() => TreemapMaxDepth = Math.Clamp(TreemapMaxDepth - 1, 1, 6));
        ToggleThemeCommand = new RelayCommand(() => IsDarkMode = !IsDarkMode);
        ClearSearchCommand = new RelayCommand(() => SearchQuery = string.Empty);
        ShowAllItemsCommand = new RelayCommand(() => ShowAllDirectoryItems(null));

        LoadBaselineSnapshotCommand = new RelayCommand(() => _ = LoadDiffSnapshotAsync(isBaseline: true));
        LoadTargetSnapshotCommand = new RelayCommand(() => _ = LoadDiffSnapshotAsync(isBaseline: false));
        UseCurrentAsTargetCommand = new RelayCommand(
            () => _ = UseCurrentScanAsDiffTargetAsync(),
            () => !IsScanning && (_diffBaseline is not null || _lastLiveScan is not null));
        RunDiffCommand = new RelayCommand(RunSnapshotDiff, () => _diffBaseline is not null && _diffTarget is not null);
        OpenSnapshotDiffHomeCommand = new RelayCommand(() => ActiveSection = AppSection.SnapshotDiff);

        RefreshDrives();
        LoadRecentSnapshots();
    }

    public ObservableCollection<DriveCardViewModel> Drives { get; } = [];
    public ObservableCollection<RecentSnapshotViewModel> RecentSnapshots { get; } = [];
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = [];
    public ObservableCollection<NodeRowViewModel> AnalyzerRows { get; } = [];
    public ObservableCollection<CategorySummaryViewModel> CategorySummaries { get; } = [];
    public ObservableCollection<ExtensionStatViewModel> ExtensionStats { get; } = [];
    public ObservableCollection<NodeRowViewModel> SelectedExtensionFiles { get; } = [];
    public ObservableCollection<DiffItemViewModel> FilteredDiffItems { get; } = [];

    public IReadOnlyList<AccentSeed> AccentChoices { get; } = Enum.GetValues<AccentSeed>();

    public RelayCommand RefreshDrivesCommand { get; }
    public RelayCommand BrowseFolderCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
    public RelayCommand ScanDriveCommand { get; }
    public RelayCommand CancelScanCommand { get; }
    public RelayCommand RescanCommand { get; }
    public RelayCommand SaveSnapshotCommand { get; }
    public RelayCommand OpenSnapshotCommand { get; }
    public RelayCommand OpenRecentSnapshotCommand { get; }
    public RelayCommand ExportCsvCommand { get; }
    public RelayCommand NavigateUpCommand { get; }
    public RelayCommand NavigateBackCommand { get; }
    public RelayCommand NavigateToBreadcrumbCommand { get; }
    public RelayCommand IncreaseDepthCommand { get; }
    public RelayCommand DecreaseDepthCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand ShowAllItemsCommand { get; }
    public RelayCommand LoadBaselineSnapshotCommand { get; }
    public RelayCommand LoadTargetSnapshotCommand { get; }
    public RelayCommand UseCurrentAsTargetCommand { get; }
    public RelayCommand RunDiffCommand { get; }
    public RelayCommand OpenSnapshotDiffHomeCommand { get; }

    public AppSection ActiveSection
    {
        get => _activeSection;
        set
        {
            if (SetProperty(ref _activeSection, value))
            {
                OnPropertyChanged(nameof(IsHomeSection));
                OnPropertyChanged(nameof(IsAnalyzerSection));
                OnPropertyChanged(nameof(IsFileTypesSection));
                OnPropertyChanged(nameof(IsSnapshotDiffSection));
            }
        }
    }

    public bool IsHomeSection
    {
        get => ActiveSection == AppSection.Home;
        set { if (value) ActiveSection = AppSection.Home; }
    }

    public bool IsAnalyzerSection
    {
        get => ActiveSection == AppSection.Analyzer;
        set { if (value) ActiveSection = AppSection.Analyzer; }
    }

    public bool IsFileTypesSection
    {
        get => ActiveSection == AppSection.FileTypes;
        set { if (value) ActiveSection = AppSection.FileTypes; }
    }

    public bool IsSnapshotDiffSection
    {
        get => ActiveSection == AppSection.SnapshotDiff;
        set { if (value) ActiveSection = AppSection.SnapshotDiff; }
    }

    public AnalyzerViewMode ViewMode
    {
        get => _viewMode;
        set
        {
            if (SetProperty(ref _viewMode, value))
            {
                if (value == AnalyzerViewMode.LargestFiles && _activeOthersNodes is not null)
                {
                    ClearOthersFilterInternal();
                }

                OnPropertyChanged(nameof(IsSplitView));
                OnPropertyChanged(nameof(IsMapOnlyView));
                OnPropertyChanged(nameof(IsListOnlyView));
                OnPropertyChanged(nameof(IsLargestFilesView));
                OnPropertyChanged(nameof(IsTreemapVisible));
                OnPropertyChanged(nameof(IsListVisible));
                RefreshAnalyzerRows();
            }
        }
    }

    public bool IsShowingOthersOnly => _activeOthersNodes is not null;
    public string ActiveOthersBannerText => _activeOthersBannerText;

    public bool IsSplitView { get => ViewMode == AnalyzerViewMode.Split; set { if (value) ViewMode = AnalyzerViewMode.Split; } }
    public bool IsMapOnlyView { get => ViewMode == AnalyzerViewMode.MapOnly; set { if (value) ViewMode = AnalyzerViewMode.MapOnly; } }
    public bool IsListOnlyView { get => ViewMode == AnalyzerViewMode.ListOnly; set { if (value) ViewMode = AnalyzerViewMode.ListOnly; } }
    public bool IsLargestFilesView { get => ViewMode == AnalyzerViewMode.LargestFiles; set { if (value) ViewMode = AnalyzerViewMode.LargestFiles; } }
    public bool IsTreemapVisible => ViewMode is AnalyzerViewMode.Split or AnalyzerViewMode.MapOnly;
    public bool IsListVisible => ViewMode is AnalyzerViewMode.Split or AnalyzerViewMode.ListOnly or AnalyzerViewMode.LargestFiles;

    public TreemapColorMode ColorMode
    {
        get => _colorMode;
        set
        {
            if (SetProperty(ref _colorMode, value))
            {
                OnPropertyChanged(nameof(IsCategoryColorMode));
                OnPropertyChanged(nameof(ColorModeLabel));
            }
        }
    }

    public bool IsCategoryColorMode
    {
        get => ColorMode == TreemapColorMode.FileCategory;
        set => ColorMode = value ? TreemapColorMode.FileCategory : TreemapColorMode.SpaceSnifferTonal;
    }

    public string ColorModeLabel => ColorMode == TreemapColorMode.FileCategory ? "File Types" : "SpaceSniffer";

    public int TreemapMaxDepth
    {
        get => _treemapMaxDepth;
        set => SetProperty(ref _treemapMaxDepth, Math.Clamp(value, 1, 6));
    }

    public bool ShowFreeSpace
    {
        get => _showFreeSpace;
        set => SetProperty(ref _showFreeSpace, value);
    }

    public bool PackSmallItems
    {
        get => _packSmallItems;
        set => SetProperty(ref _packSmallItems, value);
    }

    public long DriveFreeBytes
    {
        get => _driveFreeBytes;
        private set
        {
            if (SetProperty(ref _driveFreeBytes, value))
            {
                OnPropertyChanged(nameof(HasDriveFreeSpace));
            }
        }
    }

    public bool HasDriveFreeSpace => DriveFreeBytes > 0 && CurrentDirectory?.Parent is null;

    public int TreemapLayoutVersion
    {
        get => _treemapLayoutVersion;
        private set => SetProperty(ref _treemapLayoutVersion, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                RefreshAnalyzerRows();
            }
        }
    }

    public FileSystemNode? CurrentDirectory
    {
        get => _currentDirectory;
        private set
        {
            if (SetProperty(ref _currentDirectory, value))
            {
                OnPropertyChanged(nameof(CanNavigateUp));
                OnPropertyChanged(nameof(HasDriveFreeSpace));
                OnPropertyChanged(nameof(CurrentDirectorySummary));
                NavigateUpCommand.RaiseCanExecuteChanged();
                ExportCsvCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public FileSystemNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (SetProperty(ref _selectedNode, value))
            {
                var match = AnalyzerRows.FirstOrDefault(r => ReferenceEquals(r.Node, value));
                if (!ReferenceEquals(_selectedRow, match))
                {
                    _selectedRow = match;
                    OnPropertyChanged(nameof(SelectedRow));
                }
            }
        }
    }

    public NodeRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                if (value is not null && !ReferenceEquals(_selectedNode, value.Node))
                {
                    _selectedNode = value.Node;
                    OnPropertyChanged(nameof(SelectedNode));
                }
            }
        }
    }

    public ExtensionStatViewModel? SelectedExtension
    {
        get => _selectedExtension;
        set
        {
            if (SetProperty(ref _selectedExtension, value))
            {
                RefreshSelectedExtensionFiles();
            }
        }
    }

    public bool IsAdministrator => Win32Native.IsRunningAsAdministrator();
    public bool NeedsElevation => !IsAdministrator;
    public bool HasScan => _currentScan is not null || _liveRootNode is not null;
    public bool IsSnapshotMode => _currentScan?.IsSnapshot ?? false;
    public string ActiveRootPath => _currentScan?.RootPath ?? string.Empty;
    public string HeaderTargetTitle => _currentScan is not null
        ? _currentScan.RootPath
        : (_liveRootNode is not null ? _liveRootNode.Name : "No target loaded");
    public string ModeBadgeText => IsScanning ? "Reading MFT..." : (IsSnapshotMode ? "Snapshot" : (HasScan ? "Live MFT" : "Idle"));

    public string CurrentDirectorySummary
    {
        get
        {
            if (CurrentDirectory is null) return string.Empty;
            string size = SizeFormatter.FormatBytes(CurrentDirectory.Size);
            return $"{CurrentDirectory.Name} — {size} ({CurrentDirectory.FileCount:N0} files, {CurrentDirectory.DirCount:N0} folders)";
        }
    }

    public bool CanNavigateUp => CurrentDirectory?.Parent is not null;
    public bool CanNavigateBack => _backHistory.Count > 0;

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                CancelScanCommand.RaiseCanExecuteChanged();
                RescanCommand.RaiseCanExecuteChanged();
                SaveSnapshotCommand.RaiseCanExecuteChanged();
                UseCurrentAsTargetCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(ModeBadgeText));
            }
        }
    }

    public double ScanProgressPercent
    {
        get => _scanProgressPercent;
        private set => SetProperty(ref _scanProgressPercent, value);
    }

    public bool IsScanIndeterminate
    {
        get => _isScanIndeterminate;
        private set => SetProperty(ref _isScanIndeterminate, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string ScanStatsText
    {
        get => _scanStatsText;
        private set => SetProperty(ref _scanStatsText, value);
    }

    public string SnackbarMessage
    {
        get => _snackbarMessage;
        private set => SetProperty(ref _snackbarMessage, value);
    }

    public bool IsSnackbarVisible
    {
        get => _isSnackbarVisible;
        private set => SetProperty(ref _isSnackbarVisible, value);
    }

    public bool IsDarkMode
    {
        get => _isDarkMode;
        set
        {
            if (SetProperty(ref _isDarkMode, value))
            {
                ThemeManager.ApplyTheme(value, _currentAccent);
                OnPropertyChanged(nameof(ThemeLabel));
            }
        }
    }

    public string ThemeLabel => IsDarkMode ? "Dark" : "Light";

    public AccentSeed CurrentAccent
    {
        get => _currentAccent;
        set
        {
            if (SetProperty(ref _currentAccent, value))
            {
                ThemeManager.ApplyTheme(_isDarkMode, value);
            }
        }
    }

    // Snapshot Diff properties
    public string BaselineSnapshotLabel => _diffBaseline is null
        ? "No baseline snapshot selected"
        : $"{Path.GetFileName(_diffBaseline.SnapshotSourcePath ?? _diffBaseline.RootPath)} ({SizeFormatter.FormatBytes(_diffBaseline.Root.Size)})";

    public string TargetSnapshotLabel
    {
        get
        {
            if (_diffTarget is null)
            {
                return "No target snapshot or live scan selected";
            }

            if (_diffTarget.IsSnapshot)
            {
                return $"{Path.GetFileName(_diffTarget.SnapshotSourcePath ?? _diffTarget.RootPath)} ({SizeFormatter.FormatBytes(_diffTarget.Root.Size)})";
            }

            return $"Live: {_diffTarget.RootPath} ({SizeFormatter.FormatBytes(_diffTarget.Root.Size)} · {_diffTarget.ScannedAtUtc.ToLocalTime():HH:mm:ss})";
        }
    }

    public bool HasDiffResult => _diffResult is not null;
    public bool IsDiffListEmpty => HasDiffResult && FilteredDiffItems.Count == 0;
    public string DiffNetDeltaText => _diffResult is null ? "—" : SizeFormatter.FormatSignedBytes(_diffResult.NetDeltaBytes);
    public string DiffAddedSummary => _diffResult is null ? "—" : $"{SizeFormatter.FormatBytes(_diffResult.TotalAddedBytes)} ({_diffResult.AddedCount:N0})";
    public string DiffRemovedSummary => _diffResult is null ? "—" : $"{SizeFormatter.FormatBytes(_diffResult.TotalRemovedBytes)} ({_diffResult.RemovedCount:N0})";
    public string DiffChangedSummary => _diffResult is null ? "—" : $"+{SizeFormatter.FormatBytes(_diffResult.TotalGrewBytes)} / -{SizeFormatter.FormatBytes(_diffResult.TotalShrankBytes)}";

    public DiffFilterKind DiffFilter
    {
        get => _diffFilter;
        set
        {
            if (SetProperty(ref _diffFilter, value))
            {
                OnPropertyChanged(nameof(IsDiffAll));
                OnPropertyChanged(nameof(IsDiffGrew));
                OnPropertyChanged(nameof(IsDiffAdded));
                OnPropertyChanged(nameof(IsDiffShrank));
                OnPropertyChanged(nameof(IsDiffRemoved));
                ApplyDiffFilters();
            }
        }
    }

    public bool IsDiffAll { get => DiffFilter == DiffFilterKind.All; set { if (value) DiffFilter = DiffFilterKind.All; } }
    public bool IsDiffGrew { get => DiffFilter == DiffFilterKind.Grew; set { if (value) DiffFilter = DiffFilterKind.Grew; } }
    public bool IsDiffAdded { get => DiffFilter == DiffFilterKind.Added; set { if (value) DiffFilter = DiffFilterKind.Added; } }
    public bool IsDiffShrank { get => DiffFilter == DiffFilterKind.Shrank; set { if (value) DiffFilter = DiffFilterKind.Shrank; } }
    public bool IsDiffRemoved { get => DiffFilter == DiffFilterKind.Removed; set { if (value) DiffFilter = DiffFilterKind.Removed; } }

    public string DiffSearchQuery
    {
        get => _diffSearchQuery;
        set { if (SetProperty(ref _diffSearchQuery, value)) ApplyDiffFilters(); }
    }

    public bool DiffFoldersOnly
    {
        get => _diffFoldersOnly;
        set
        {
            if (SetProperty(ref _diffFoldersOnly, value))
            {
                if (value && _diffFilesOnly) { _diffFilesOnly = false; OnPropertyChanged(nameof(DiffFilesOnly)); }
                ApplyDiffFilters();
            }
        }
    }

    public bool DiffFilesOnly
    {
        get => _diffFilesOnly;
        set
        {
            if (SetProperty(ref _diffFilesOnly, value))
            {
                if (value && _diffFoldersOnly) { _diffFoldersOnly = false; OnPropertyChanged(nameof(DiffFoldersOnly)); }
                ApplyDiffFilters();
            }
        }
    }

    public void RefreshDrives()
    {
        Drives.Clear();
        foreach (DriveSummary drive in DriveService.GetAvailableDrives())
        {
            Drives.Add(new DriveCardViewModel(drive));
        }
    }

    private void LoadRecentSnapshots()
    {
        RecentSnapshots.Clear();
        foreach (var entry in RecentSnapshotsStore.Load())
        {
            RecentSnapshots.Add(new RecentSnapshotViewModel { Entry = entry });
        }
    }

    private void BrowseAndScanFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select a folder to analyze"
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            _ = StartScanAsync(dialog.FolderName);
        }
    }

    public async Task StartScanAsync(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return;
        }

        string fullPath = NtfsMftScanner.NormalizeRootPath(rootPath);
        if (!ValidateNtfsVolume(fullPath))
        {
            return;
        }

        if (!IsAdministrator)
        {
            PromptAndRestartAsAdmin(fullPath, askConfirmation: true);
            return;
        }

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        CancellationToken ct = _scanCts.Token;

        _currentScan = null;
        _liveRootNode = null;
        _backHistory.Clear();
        ClearOthersFilterInternal();
        _searchQuery = string.Empty;
        OnPropertyChanged(nameof(SearchQuery));
        OnPropertyChanged(nameof(CanNavigateBack));

        IsScanning = true;
        IsScanIndeterminate = false;
        ScanProgressPercent = 2;
        StatusMessage = $"Reading NTFS $MFT for {fullPath}...";
        ScanStatsText = "Opening NTFS volume...";
        ActiveSection = AppSection.Analyzer;

        DriveService.TryGetDriveSpace(fullPath, out _, out long driveFree, out bool isDriveRoot);
        DriveFreeBytes = isDriveRoot ? driveFree : 0;

        var progress = new Progress<ScanProgress>(p =>
        {
            StatusMessage = p.Phase;
            ScanProgressPercent = p.ProgressPercent;
            ScanStatsText = $"{p.RecordsScanned:N0} / {p.TotalRecords:N0} MFT records · {p.FilesScanned:N0} files · {SizeFormatter.FormatBytes(p.TotalBytes)} · {p.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s";
        });

        try
        {
            ScanResult result = await _scanner.ScanAsync(fullPath, progress: progress, ct: ct);

            ApplyLoadedScan(result);
            string elapsedStr = result.Duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);
            StatusMessage = $"MFT index complete: {result.RootPath}";
            ScanStatsText = $"{result.Root.FileCount:N0} files · {result.Root.DirCount:N0} folders · {SizeFormatter.FormatBytes(result.Root.Size)} in {elapsedStr}s";
            ShowSnackbar($"Indexed {SizeFormatter.FormatBytes(result.Root.Size)} from MFT in {elapsedStr}s");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "MFT scan cancelled.";
            ShowSnackbar("Scan cancelled");
        }
        catch (UnauthorizedAccessException)
        {
            PromptAndRestartAsAdmin(fullPath, askConfirmation: true);
        }
        catch (Exception ex)
        {
            StatusMessage = $"MFT scan failed: {ex.Message}";
            ShowSnackbar($"MFT scan error: {ex.Message}");
        }
        finally
        {
            IsScanning = false;
            IsScanIndeterminate = false;
            ScanProgressPercent = HasScan ? 100 : 0;
        }
    }

    public void PromptAndRestartAsAdmin(string? autoScanPath, bool askConfirmation, string? diffBaselineSnapshotPath = null)
    {
        if (askConfirmation)
        {
            MessageBoxResult res = MessageBox.Show(
                "Direct NTFS Master File Table (MFT) indexing requires Administrator privileges.\n\nRestart SimpleDiskAnalyzer as Administrator now?",
                "Administrator Privileges Required",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (res != MessageBoxResult.Yes)
            {
                StatusMessage = "MFT scan cancelled (Administrator privileges required).";
                return;
            }
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            ShowSnackbar("Unable to determine executable path for elevation.");
            return;
        }

        string args = string.Empty;
        if (!string.IsNullOrWhiteSpace(diffBaselineSnapshotPath))
        {
            args = $"--diff-current {Win32Native.QuoteWindowsCommandLineArg(diffBaselineSnapshotPath)}";
        }
        else if (!string.IsNullOrWhiteSpace(autoScanPath))
        {
            args = $"--scan {Win32Native.QuoteWindowsCommandLineArg(autoScanPath)}";
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = args
            };
            Process.Start(psi);
            Application.Current?.Shutdown();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Elevation cancelled or failed: {ex.Message}";
            ShowSnackbar("Administrator elevation cancelled");
        }
    }

    public bool HasCachedLiveScanFor(string path)
        => _liveScanCache.ContainsKey(NtfsMftScanner.NormalizeRootPath(path));

    private bool ValidateNtfsVolume(string normalizedPath)
    {
        string? volumeRoot = Path.GetPathRoot(normalizedPath);
        if (string.IsNullOrEmpty(volumeRoot))
        {
            return true;
        }

        try
        {
            var di = new DriveInfo(volumeRoot);
            if (di.IsReady && !string.Equals(di.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            {
                string msg = $"Volume {volumeRoot} is {di.DriveFormat}. Direct MFT indexing requires an NTFS volume.";
                StatusMessage = msg;
                ShowSnackbar(msg);
                return false;
            }
        }
        catch
        {
            // Let scanner surface drive errors cleanly
        }

        return true;
    }

    public void ApplyLoadedScan(ScanResult result)
    {
        _currentScan = result;
        _liveRootNode = result.Root;
        _backHistory.Clear();
        ClearOthersFilterInternal();
        DriveFreeBytes = result.DriveFreeBytes;

        if (!result.IsSnapshot)
        {
            string normalized = NtfsMftScanner.NormalizeRootPath(result.RootPath);
            _liveScanCache[normalized] = result;
            _lastLiveScan = result;
        }

        OnPropertyChanged(nameof(HasScan));
        OnPropertyChanged(nameof(IsSnapshotMode));
        OnPropertyChanged(nameof(ActiveRootPath));
        OnPropertyChanged(nameof(HeaderTargetTitle));
        OnPropertyChanged(nameof(ModeBadgeText));
        OnPropertyChanged(nameof(CanNavigateBack));

        RescanCommand.RaiseCanExecuteChanged();
        SaveSnapshotCommand.RaiseCanExecuteChanged();
        UseCurrentAsTargetCommand.RaiseCanExecuteChanged();

        NavigateToDirectory(result.Root, pushHistory: false);
        RefreshFileTypesView();
        TreemapLayoutVersion++;
    }

    public void NavigateToDirectory(FileSystemNode directory, bool pushHistory)
    {
        if (!directory.IsDirectory)
        {
            return;
        }

        if (pushHistory && CurrentDirectory is not null && !ReferenceEquals(CurrentDirectory, directory))
        {
            _backHistory.Push(CurrentDirectory);
            OnPropertyChanged(nameof(CanNavigateBack));
            NavigateBackCommand.RaiseCanExecuteChanged();
        }

        CurrentDirectory = directory;
        ClearOthersFilterInternal();
        SelectedNode = null;
        SelectedRow = null;
        RebuildBreadcrumbs();
        RefreshAnalyzerRows();
        TreemapLayoutVersion++;
    }

    public void InspectOthersGroup(TreemapRect othersRect)
    {
        if (othersRect.GroupedNodes is null || othersRect.GroupedNodes.Count == 0)
        {
            return;
        }

        _activeOthersNodes = othersRect.GroupedNodes;
        _activeOthersParentDirectory = othersRect.ParentDirectory;

        string parentSuffix = (othersRect.ParentDirectory is not null &&
                               CurrentDirectory is not null &&
                               !ReferenceEquals(othersRect.ParentDirectory, CurrentDirectory))
            ? $" in {othersRect.ParentDirectory.Name}"
            : string.Empty;

        _activeOthersBannerText = $"Showing Others only — {othersRect.GroupedItemCount:N0} items ({othersRect.SizeText}){parentSuffix}";
        OnPropertyChanged(nameof(IsShowingOthersOnly));
        OnPropertyChanged(nameof(ActiveOthersBannerText));

        if (ViewMode is AnalyzerViewMode.MapOnly or AnalyzerViewMode.LargestFiles)
        {
            ViewMode = AnalyzerViewMode.Split;
        }
        else
        {
            RefreshAnalyzerRows();
        }
    }

    public void ShowAllDirectoryItems(FileSystemNode? targetDirectory = null)
    {
        ClearOthersFilterInternal();

        if (targetDirectory is not null && !ReferenceEquals(targetDirectory, CurrentDirectory))
        {
            NavigateToDirectory(targetDirectory, pushHistory: true);
        }
        else
        {
            RefreshAnalyzerRows();
        }

        if (ViewMode == AnalyzerViewMode.MapOnly)
        {
            ViewMode = AnalyzerViewMode.Split;
        }
    }

    private void ClearOthersFilterInternal()
    {
        if (_activeOthersNodes is null && string.IsNullOrEmpty(_activeOthersBannerText))
        {
            return;
        }

        _activeOthersNodes = null;
        _activeOthersParentDirectory = null;
        _activeOthersBannerText = string.Empty;
        OnPropertyChanged(nameof(IsShowingOthersOnly));
        OnPropertyChanged(nameof(ActiveOthersBannerText));
    }

    public void NavigateUp()
    {
        if (CurrentDirectory?.Parent is { } parent)
        {
            NavigateToDirectory(parent, pushHistory: true);
        }
    }

    public void NavigateBack()
    {
        if (_backHistory.Count > 0)
        {
            FileSystemNode prev = _backHistory.Pop();
            OnPropertyChanged(nameof(CanNavigateBack));
            NavigateBackCommand.RaiseCanExecuteChanged();
            NavigateToDirectory(prev, pushHistory: false);
        }
    }

    private void RebuildBreadcrumbs()
    {
        Breadcrumbs.Clear();
        if (CurrentDirectory is null)
        {
            return;
        }

        List<FileSystemNode> chain = CurrentDirectory.GetBreadcrumbChain();
        for (int i = 0; i < chain.Count; i++)
        {
            Breadcrumbs.Add(new BreadcrumbItem
            {
                Label = chain[i].Name,
                Node = chain[i],
                IsLast = i == chain.Count - 1
            });
        }
    }

    public void RefreshAnalyzerRows()
    {
        AnalyzerRows.Clear();
        if (CurrentDirectory is null)
        {
            return;
        }

        string rootPath = ActiveRootPath;
        long parentSize = Math.Max(1, CurrentDirectory.Size);

        if (ViewMode == AnalyzerViewMode.LargestFiles)
        {
            IReadOnlyList<FileSystemNode> largest = NodeQueryService.GetTopLargestFiles(CurrentDirectory, 500, SearchQuery);
            foreach (FileSystemNode file in largest)
            {
                AnalyzerRows.Add(new NodeRowViewModel(file, parentSize, rootPath, showRelativePath: true));
            }
        }
        else
        {
            IReadOnlyList<FileSystemNode> source = _activeOthersNodes ?? CurrentDirectory.Children;
            long rowBaseSize = (_activeOthersNodes is not null && _activeOthersParentDirectory is not null)
                ? Math.Max(1, _activeOthersParentDirectory.Size)
                : parentSize;
            bool showRel = _activeOthersNodes is not null &&
                           _activeOthersParentDirectory is not null &&
                           !ReferenceEquals(_activeOthersParentDirectory, CurrentDirectory);

            var sorted = new List<FileSystemNode>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                var child = source[i];
                if (string.IsNullOrWhiteSpace(SearchQuery) || NodeQueryService.SubtreeMatches(child, SearchQuery))
                {
                    sorted.Add(child);
                }
            }

            sorted.Sort(static (a, b) =>
            {
                int cmp = b.Size.CompareTo(a.Size);
                return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            foreach (FileSystemNode item in sorted)
            {
                AnalyzerRows.Add(new NodeRowViewModel(item, rowBaseSize, rootPath, showRelativePath: showRel));
            }
        }

        OnPropertyChanged(nameof(CurrentDirectorySummary));
    }

    private void RefreshFileTypesView()
    {
        CategorySummaries.Clear();
        ExtensionStats.Clear();
        SelectedExtensionFiles.Clear();

        FileSystemNode? root = _currentScan?.Root ?? _liveRootNode;
        if (root is null)
        {
            return;
        }

        FileTypeAnalysisSummary summary = NodeQueryService.GetFileTypeStats(root);
        long total = Math.Max(1, summary.TotalFileBytes);

        foreach (var kvp in summary.CategorySizes.OrderByDescending(k => k.Value))
        {
            double pct = (double)kvp.Value / total * 100.0;
            CategorySummaries.Add(new CategorySummaryViewModel
            {
                Category = kvp.Key,
                Name = FileCategoryClassifier.GetDisplayName(kvp.Key),
                SizeFormatted = SizeFormatter.FormatBytes(kvp.Value),
                PercentFormatted = SizeFormatter.FormatPercent(kvp.Value, summary.TotalFileBytes),
                PercentValue = pct
            });
        }

        foreach (FileTypeStat stat in summary.ExtensionStats)
        {
            ExtensionStats.Add(new ExtensionStatViewModel { Stat = stat });
        }

        SelectedExtension = ExtensionStats.FirstOrDefault();
    }

    private void RefreshSelectedExtensionFiles()
    {
        SelectedExtensionFiles.Clear();
        FileSystemNode? root = _currentScan?.Root ?? _liveRootNode;
        if (root is null || SelectedExtension is null)
        {
            return;
        }

        IReadOnlyList<FileSystemNode> files = NodeQueryService.GetFilesByExtension(root, SelectedExtension.Extension, 300);
        long total = Math.Max(1, SelectedExtension.Stat.TotalSize);
        foreach (FileSystemNode file in files)
        {
            SelectedExtensionFiles.Add(new NodeRowViewModel(file, total, ActiveRootPath, showRelativePath: true));
        }
    }

    public async Task SaveSnapshotAsync()
    {
        if (_currentScan is null)
        {
            return;
        }

        string safeName = string.Join("_", _currentScan.Root.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "Drive";

        var dialog = new SaveFileDialog
        {
            Title = "Save Disk Snapshot",
            Filter = "SimpleDiskAnalyzer Snapshot (*.sdasnap)|*.sdasnap",
            FileName = $"{safeName}_{DateTime.Now:yyyyMMdd_HHmm}.sdasnap",
            DefaultExt = ".sdasnap"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            StatusMessage = "Saving snapshot...";
            await SnapshotSerializer.SaveAsync(_currentScan, dialog.FileName);
            RecentSnapshotsStore.AddOrUpdate(new RecentSnapshotEntry
            {
                FilePath = dialog.FileName,
                RootPath = _currentScan.RootPath,
                ScannedAtUtc = _currentScan.ScannedAtUtc,
                TotalBytes = _currentScan.Root.Size
            });
            LoadRecentSnapshots();
            StatusMessage = $"Snapshot saved: {dialog.FileName}";
            ShowSnackbar($"Snapshot saved ({Path.GetFileName(dialog.FileName)})");
        }
        catch (Exception ex)
        {
            ShowSnackbar($"Failed to save snapshot: {ex.Message}");
        }
    }

    public async Task OpenSnapshotAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open Disk Snapshot",
            Filter = "SimpleDiskAnalyzer Snapshot (*.sdasnap)|*.sdasnap"
        };

        if (dialog.ShowDialog() == true)
        {
            await LoadSnapshotFromPathAsync(dialog.FileName);
        }
    }

    public async Task LoadSnapshotFromPathAsync(string filePath)
    {
        try
        {
            StatusMessage = $"Loading snapshot {Path.GetFileName(filePath)}...";
            ScanResult loaded = await SnapshotSerializer.LoadAsync(filePath);
            ApplyLoadedScan(loaded);
            ActiveSection = AppSection.Analyzer;

            RecentSnapshotsStore.AddOrUpdate(new RecentSnapshotEntry
            {
                FilePath = filePath,
                RootPath = loaded.RootPath,
                ScannedAtUtc = loaded.ScannedAtUtc,
                TotalBytes = loaded.Root.Size
            });
            LoadRecentSnapshots();

            StatusMessage = $"Loaded snapshot: {Path.GetFileName(filePath)} ({loaded.RootPath})";
            ScanStatsText = $"{loaded.Root.FileCount:N0} files · {loaded.Root.DirCount:N0} folders · {SizeFormatter.FormatBytes(loaded.Root.Size)} · Captured {loaded.ScannedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}";
            ShowSnackbar($"Snapshot loaded: {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to open snapshot: {ex.Message}";
            ShowSnackbar($"Snapshot error: {ex.Message}");
        }
    }

    public async Task ExportCsvAsync()
    {
        if (CurrentDirectory is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export Analysis to CSV",
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"DiskAnalysis_{DateTime.Now:yyyyMMdd_HHmm}.csv",
            DefaultExt = ".csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            bool recursive = ViewMode == AnalyzerViewMode.LargestFiles;
            await SnapshotSerializer.ExportCsvAsync(CurrentDirectory, dialog.FileName, recursive);
            ShowSnackbar($"Exported CSV to {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex)
        {
            ShowSnackbar($"CSV export failed: {ex.Message}");
        }
    }

    private async Task LoadDiffSnapshotAsync(bool isBaseline)
    {
        var dialog = new OpenFileDialog
        {
            Title = isBaseline ? "Select Baseline Snapshot (Before)" : "Select Target Snapshot (After)",
            Filter = "SimpleDiskAnalyzer Snapshot (*.sdasnap)|*.sdasnap"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            ScanResult loaded = await SnapshotSerializer.LoadAsync(dialog.FileName);
            if (isBaseline)
            {
                _diffBaseline = loaded;
                OnPropertyChanged(nameof(BaselineSnapshotLabel));
            }
            else
            {
                _diffTarget = loaded;
                OnPropertyChanged(nameof(TargetSnapshotLabel));
            }

            UseCurrentAsTargetCommand.RaiseCanExecuteChanged();
            RunDiffCommand.RaiseCanExecuteChanged();
            if (_diffBaseline is not null && _diffTarget is not null)
            {
                RunSnapshotDiff();
            }
        }
        catch (Exception ex)
        {
            ShowSnackbar($"Failed to load snapshot: {ex.Message}");
        }
    }

    public async Task LoadBaselineAndCompareWithCurrentAsync(string baselineSnapshotPath)
    {
        ActiveSection = AppSection.SnapshotDiff;
        try
        {
            ScanResult loaded = await SnapshotSerializer.LoadAsync(baselineSnapshotPath);
            _diffBaseline = loaded;
            OnPropertyChanged(nameof(BaselineSnapshotLabel));
            UseCurrentAsTargetCommand.RaiseCanExecuteChanged();
            RunDiffCommand.RaiseCanExecuteChanged();

            await UseCurrentScanAsDiffTargetAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to load baseline snapshot: {ex.Message}";
            ShowSnackbar($"Snapshot error: {ex.Message}");
        }
    }

    public async Task UseCurrentScanAsDiffTargetAsync()
    {
        if (IsScanning)
        {
            return;
        }

        string? targetPath = _diffBaseline is not null
            ? NtfsMftScanner.NormalizeRootPath(_diffBaseline.RootPath)
            : (_lastLiveScan is not null ? NtfsMftScanner.NormalizeRootPath(_lastLiveScan.RootPath) : null);

        if (string.IsNullOrEmpty(targetPath))
        {
            ShowSnackbar("Load a baseline snapshot or complete a live scan first.");
            return;
        }

        // Reuse cached live scan from Analyzer if available and not already selected as the diff target
        if (_liveScanCache.TryGetValue(targetPath, out ScanResult? cachedLive) &&
            !ReferenceEquals(_diffTarget, cachedLive))
        {
            _diffTarget = cachedLive;
            OnPropertyChanged(nameof(TargetSnapshotLabel));
            RunDiffCommand.RaiseCanExecuteChanged();
            ShowSnackbar($"Using cached live scan of {cachedLive.RootPath} ({cachedLive.ScannedAtUtc.ToLocalTime():HH:mm:ss})");
            if (_diffBaseline is not null)
            {
                RunSnapshotDiff();
            }
            return;
        }

        if (!ValidateNtfsVolume(targetPath))
        {
            return;
        }

        if (!IsAdministrator)
        {
            PromptAndRestartAsAdmin(
                targetPath,
                askConfirmation: true,
                diffBaselineSnapshotPath: _diffBaseline?.SnapshotSourcePath);
            return;
        }

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        CancellationToken ct = _scanCts.Token;

        IsScanning = true;
        IsScanIndeterminate = false;
        ScanProgressPercent = 2;
        StatusMessage = $"Scanning live disk {targetPath} for snapshot comparison...";
        ScanStatsText = "Opening NTFS volume...";

        var progress = new Progress<ScanProgress>(p =>
        {
            StatusMessage = p.Phase;
            ScanProgressPercent = p.ProgressPercent;
            ScanStatsText = $"{p.RecordsScanned:N0} / {p.TotalRecords:N0} MFT records · {p.FilesScanned:N0} files · {SizeFormatter.FormatBytes(p.TotalBytes)} · {p.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s";
        });

        try
        {
            ScanResult liveResult = await _scanner.ScanAsync(targetPath, progress: progress, ct: ct);

            _liveScanCache[targetPath] = liveResult;
            _lastLiveScan = liveResult;
            if (_currentScan is null)
            {
                ApplyLoadedScan(liveResult);
            }
            else
            {
                UseCurrentAsTargetCommand.RaiseCanExecuteChanged();
            }

            _diffTarget = liveResult;
            OnPropertyChanged(nameof(TargetSnapshotLabel));
            RunDiffCommand.RaiseCanExecuteChanged();

            string elapsedStr = liveResult.Duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);
            StatusMessage = $"Live MFT scan complete for Diff: {liveResult.RootPath}";
            ScanStatsText = $"{liveResult.Root.FileCount:N0} files · {liveResult.Root.DirCount:N0} folders · {SizeFormatter.FormatBytes(liveResult.Root.Size)} in {elapsedStr}s";
            ShowSnackbar($"Scanned {liveResult.RootPath} for comparison in {elapsedStr}s");

            if (_diffBaseline is not null)
            {
                RunSnapshotDiff();
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Live comparison scan cancelled.";
            ShowSnackbar("Scan cancelled");
        }
        catch (UnauthorizedAccessException)
        {
            PromptAndRestartAsAdmin(
                targetPath,
                askConfirmation: true,
                diffBaselineSnapshotPath: _diffBaseline?.SnapshotSourcePath);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Live comparison scan failed: {ex.Message}";
            ShowSnackbar($"Scan error: {ex.Message}");
        }
        finally
        {
            IsScanning = false;
            IsScanIndeterminate = false;
            ScanProgressPercent = _diffTarget is not null ? 100 : 0;
        }
    }

    public void SetDiffPairAndCompare(ScanResult baseline, ScanResult target)
    {
        _diffBaseline = baseline;
        _diffTarget = target;
        OnPropertyChanged(nameof(BaselineSnapshotLabel));
        OnPropertyChanged(nameof(TargetSnapshotLabel));
        RunDiffCommand.RaiseCanExecuteChanged();
        RunSnapshotDiff();
    }

    private void RunSnapshotDiff()
    {
        if (_diffBaseline is null || _diffTarget is null)
        {
            return;
        }

        _diffResult = SnapshotDiffer.Compare(_diffBaseline, _diffTarget);
        OnPropertyChanged(nameof(HasDiffResult));
        OnPropertyChanged(nameof(DiffNetDeltaText));
        OnPropertyChanged(nameof(DiffAddedSummary));
        OnPropertyChanged(nameof(DiffRemovedSummary));
        OnPropertyChanged(nameof(DiffChangedSummary));
        ApplyDiffFilters();
    }

    private void ApplyDiffFilters()
    {
        FilteredDiffItems.Clear();
        if (_diffResult is null)
        {
            OnPropertyChanged(nameof(IsDiffListEmpty));
            return;
        }

        string q = DiffSearchQuery.Trim();
        int count = 0;
        foreach (SnapshotDiffItem item in _diffResult.Items)
        {
            if (DiffFoldersOnly && !item.IsDirectory) continue;
            if (DiffFilesOnly && item.IsDirectory) continue;

            bool kindMatch = DiffFilter switch
            {
                DiffFilterKind.Grew => item.Kind == DiffKind.Grew,
                DiffFilterKind.Added => item.Kind == DiffKind.Added,
                DiffFilterKind.Shrank => item.Kind == DiffKind.Shrank,
                DiffFilterKind.Removed => item.Kind == DiffKind.Removed,
                _ => true
            };
            if (!kindMatch) continue;

            if (!string.IsNullOrEmpty(q) &&
                !item.RelativePath.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FilteredDiffItems.Add(new DiffItemViewModel { Item = item });
            count++;
            if (count >= 2000)
            {
                break; // Keep DataGrid snappy on huge diffs
            }
        }

        OnPropertyChanged(nameof(IsDiffListEmpty));
    }

    public void RevealInExplorer(FileSystemNode node)
    {
        if (IsSnapshotMode || string.IsNullOrEmpty(ActiveRootPath))
        {
            return;
        }

        string fullPath = node.GetFullPath(ActiveRootPath);
        try
        {
            if (File.Exists(fullPath) || Directory.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            ShowSnackbar($"Could not open Explorer: {ex.Message}");
        }
    }

    public void CopyNodePath(FileSystemNode node)
    {
        string path = string.IsNullOrEmpty(ActiveRootPath) ? node.GetRelativePath() : node.GetFullPath(ActiveRootPath);
        try
        {
            Clipboard.SetText(path);
            ShowSnackbar("Copied path to clipboard");
        }
        catch
        {
            // Clipboard may be temporarily locked
        }
    }

    public void MoveNodeToRecycleBin(FileSystemNode node)
    {
        if (IsSnapshotMode || string.IsNullOrEmpty(ActiveRootPath) || node.Parent is null)
        {
            return;
        }

        string fullPath = node.GetFullPath(ActiveRootPath);
        MessageBoxResult confirm = MessageBox.Show(
            $"Move '{node.Name}' ({SizeFormatter.FormatBytes(node.Size)}) to the Recycle Bin?\n\n{fullPath}",
            "Move to Recycle Bin",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        (bool success, int err) = Win32Native.MoveToRecycleBin(fullPath);
        if (!success)
        {
            ShowSnackbar($"Delete failed (code {err})");
            return;
        }

        if (ReferenceEquals(CurrentDirectory, node) && node.Parent is not null)
        {
            CurrentDirectory = node.Parent;
        }

        NodeQueryService.RemoveNodeAndUpdateAncestors(node);
        if (_activeOthersNodes is not null)
        {
            var remaining = _activeOthersNodes.Where(n => !ReferenceEquals(n, node)).ToArray();
            if (remaining.Length == 0)
            {
                ClearOthersFilterInternal();
            }
            else
            {
                _activeOthersNodes = remaining;
                long sumBytes = remaining.Sum(n => n.Size);
                _activeOthersBannerText = $"Showing Others only — {remaining.Length:N0} items ({SizeFormatter.FormatBytes(sumBytes)})";
                OnPropertyChanged(nameof(ActiveOthersBannerText));
            }
        }
        RefreshAnalyzerRows();
        RefreshFileTypesView();
        TreemapLayoutVersion++;
        ShowSnackbar($"Moved '{node.Name}' to Recycle Bin");
    }

    public void JumpToFileLocation(FileSystemNode fileNode)
    {
        if (fileNode.Parent is null)
        {
            return;
        }

        NavigateToDirectory(fileNode.Parent, pushHistory: true);
        if (ViewMode == AnalyzerViewMode.LargestFiles)
        {
            ViewMode = AnalyzerViewMode.Split;
        }
        SelectedNode = fileNode;
        ActiveSection = AppSection.Analyzer;
    }

    public void ShowSnackbar(string message)
    {
        SnackbarMessage = message;
        IsSnackbarVisible = true;
        _snackbarTimer.Stop();
        _snackbarTimer.Start();
    }
}
