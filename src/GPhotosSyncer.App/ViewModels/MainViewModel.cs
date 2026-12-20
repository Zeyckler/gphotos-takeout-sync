using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPhotosSyncer.App.Localization;
using GPhotosSyncer.App.Models;
using GPhotosSyncer.App.Services;
using GPhotosSyncer.Core;

namespace GPhotosSyncer.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    // Properties that change WHAT a plan would do; editing any of them invalidates a computed plan
    // so the user can never execute a plan that no longer matches the UI.
    static readonly HashSet<string> PlanInputs = new()
    {
        nameof(Destination), nameof(SkipJson), nameof(ExcludeTrash),
        nameof(ComparisonIndex), nameof(DeletionIndex),
        nameof(AllPartsPresent), nameof(DeleteDestOnly)
    };

    readonly ProfileService _profiles = new();
    CancellationTokenSource? _cts;
    SyncPlan? _plan;

    public ObservableCollection<SourceItem> Sources { get; } = new();
    public ObservableCollection<string> Log { get; } = new();

    public IReadOnlyList<LocalizedOption> ComparisonOptions { get; } =
    [
        new("Cmp_NameSize"),
        new("Cmp_NameSizeDate"),
        new("Cmp_Hash")
    ];

    public IReadOnlyList<LocalizedOption> DeletionOptions { get; } =
    [
        new("Del_AddOnly"),
        new("Del_Report"),
        new("Del_Quarantine"),
        new("Del_Mirror")
    ];

    /// <summary>Exposed so XAML can bind localized strings via {Binding Loc[Key]}.</summary>
    public Localizer Loc => Localizer.Instance;

    /// <summary>Supplied by the View — the folder picker needs the window's WindowId.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAnalyze))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    public partial string Destination { get; set; }

    [ObservableProperty] public partial bool SkipJson { get; set; }
    [ObservableProperty] public partial bool ExcludeTrash { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedComparison))]
    public partial int ComparisonIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMirror))]
    [NotifyPropertyChangedFor(nameof(ShowOrphans))]
    [NotifyPropertyChangedFor(nameof(SelectedDeletion))]
    public partial int DeletionIndex { get; set; }

    [ObservableProperty] public partial bool AllPartsPresent { get; set; }
    [ObservableProperty] public partial bool DeleteDestOnly { get; set; }
    [ObservableProperty] public partial double ParallelCopies { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAnalyze))]
    [NotifyPropertyChangedFor(nameof(CanSync))]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSync))]
    [NotifyCanExecuteChangedFor(nameof(SyncCommand))]
    public partial bool HasPlan { get; set; }

    [ObservableProperty] public partial string StatusText { get; set; }
    [ObservableProperty] public partial double ProgressValue { get; set; }
    [ObservableProperty] public partial bool ProgressActive { get; set; }
    [ObservableProperty] public partial bool ProgressIndeterminate { get; set; }

    [ObservableProperty] public partial string SummaryCopy { get; set; }
    [ObservableProperty] public partial string SummaryUnchanged { get; set; }
    [ObservableProperty] public partial string SummaryJson { get; set; }
    [ObservableProperty] public partial string SummaryZoneMedia { get; set; }
    [ObservableProperty] public partial string SummaryProtected { get; set; }
    [ObservableProperty] public partial string SummaryConflicts { get; set; }

    public LanguageOption SelectedLanguage
    {
        get => Loc.Languages.FirstOrDefault(l => l.Code == Loc.Language) ?? Loc.Languages[0];
        set
        {
            if (value is not null && Loc.Language != value.Code)
                Loc.Language = value.Code;
        }
    }

    public LocalizedOption SelectedComparison
    {
        get => ComparisonOptions[Math.Clamp(ComparisonIndex, 0, ComparisonOptions.Count - 1)];
        set
        {
            if (value is null) return;
            for (int i = 0; i < ComparisonOptions.Count; i++)
            {
                if (ReferenceEquals(ComparisonOptions[i], value))
                {
                    ComparisonIndex = i;
                    return;
                }
            }
        }
    }

    public LocalizedOption SelectedDeletion
    {
        get => DeletionOptions[Math.Clamp(DeletionIndex, 0, DeletionOptions.Count - 1)];
        set
        {
            if (value is null) return;
            for (int i = 0; i < DeletionOptions.Count; i++)
            {
                if (ReferenceEquals(DeletionOptions[i], value))
                {
                    DeletionIndex = i;
                    return;
                }
            }
        }
    }

    public bool IsMirror => DeletionIndex == 3;
    public bool ShowOrphans => DeletionIndex != 0;
    public bool CanAnalyze => Sources.Count > 0 && !string.IsNullOrWhiteSpace(Destination) && !IsBusy;
    public bool CanSync => HasPlan && !IsBusy;
    /// <summary>True when no operation is running — drives the lock of the whole input area.</summary>
    public bool NotBusy => !IsBusy;

    int ParallelValue => (int)Math.Clamp(double.IsNaN(ParallelCopies) ? 2 : ParallelCopies, 1, 16);

    public MainViewModel()
    {
        Destination = "";
        SkipJson = true;
        ExcludeTrash = true;
        ParallelCopies = 2;
        StatusText = "";
        SummaryCopy = "";
        SummaryUnchanged = "";
        SummaryJson = "";
        SummaryZoneMedia = "";
        SummaryProtected = "";
        SummaryConflicts = "";

        Sources.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanAnalyze));
            AnalyzeCommand.NotifyCanExecuteChanged();
            InvalidatePlan();
        };
        LoadProfile();
        StatusText = L("Status_Ready");
        Localizer.Instance.PropertyChanged += OnLocaleChanged;
    }

    public void Shutdown()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        Localizer.Instance.PropertyChanged -= OnLocaleChanged;
        SaveProfile();
    }

    void OnLocaleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Localizer.Language)) return;
        OnPropertyChanged(nameof(SelectedLanguage));
        foreach (var opt in ComparisonOptions) opt.Refresh();
        foreach (var opt in DeletionOptions) opt.Refresh();
        SaveProfile();
        if (!IsBusy && !HasPlan) StatusText = L("Status_Ready");
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not null && PlanInputs.Contains(e.PropertyName))
            InvalidatePlan();
    }

    /// <summary>Discards a stale plan so Sync can't run settings the user has since changed.</summary>
    void InvalidatePlan()
    {
        if (_plan is null && !HasPlan) return;
        _plan = null;
        HasPlan = false;
        StatusText = L("Status_OptionsChanged");
    }

    [RelayCommand]
    private async Task AddSourceAsync()
    {
        if (PickFolder is null) return;
        var path = await PickFolder();
        if (!string.IsNullOrWhiteSpace(path)) AddFromPaths(new[] { path });
    }

    /// <summary>Adds one or more picked/dropped folders. If a folder contains several Takeout
    /// parts (e.g. the Downloads folder with all the takeout-… subfolders), they are all added.</summary>
    public void AddFromPaths(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var p in paths) added += AddOneOrParts(p);
        AddLog(added > 0
            ? Localizer.Instance.Format("Log_SourcesAdded", added)
            : L("Log_NoTakeout"));
    }

    int AddOneOrParts(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return 0;

        var found = new List<string>();
        if (TakeoutLocator.FindPhotoBase(path) is not null) found.Add(path);
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(path))
                if (TakeoutLocator.FindPhotoBase(sub) is not null) found.Add(sub);
        }
        catch { /* unreadable folder */ }

        if (found.Count == 0) found.Add(path); // trust an explicit pick even with an unusual layout

        int n = 0;
        foreach (var f in found)
        {
            if (Sources.Any(s => string.Equals(s.InputPath, f, StringComparison.OrdinalIgnoreCase))) continue;
            Sources.Add(new SourceItem(f));
            n++;
        }
        return n;
    }

    [RelayCommand]
    private void RemoveSource(SourceItem? item)
    {
        if (item is not null) Sources.Remove(item);
    }

    [RelayCommand]
    private async Task PickDestAsync()
    {
        if (PickFolder is null) return;
        var path = await PickFolder();
        if (!string.IsNullOrWhiteSpace(path)) Destination = path;
    }

    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private async Task AnalyzeAsync()
    {
        if (!CanAnalyze) return;

        var bases = Sources.Select(s => s.ResolvedBase).ToList();
        var dest = Destination;

        var overlap = PathValidator.FindOverlap(bases, dest);
        if (overlap is not null)
        {
            StatusText = L("Status_InvalidPaths");
            AddLog("ERROR: " + FormatOverlap(overlap));
            return;
        }

        IsBusy = true;
        ProgressActive = true;
        ProgressIndeterminate = true;
        HasPlan = false;
        _plan = null;
        StatusText = L("Status_Analyzing");
        ResetCts();

        var opts = BuildOptions();
        var token = _cts!.Token;
        var log = new Progress<PlanProgress>(p => AddLog(FormatPlanProgress(p)));

        try
        {
            var plan = await Task.Run(() => new SyncPlanner(opts).Build(bases, dest, log, token), token);
            _plan = plan;
            UpdateSummary(plan);
            HasPlan = true;
            StatusText = Localizer.Instance.Format("Status_AnalysisReady", plan.CopyCount, Fmt(plan.CopyBytes));
            AddLog(StatusText);
        }
        catch (OperationCanceledException) { StatusText = L("Status_AnalysisCancelled"); AddLog(StatusText); }
        catch (Exception ex) { StatusText = L("Status_AnalysisError"); AddLog("ERROR: " + ex.Message); }
        finally
        {
            IsBusy = false;
            ProgressActive = false;
            ProgressIndeterminate = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSync))]
    private async Task SyncAsync()
    {
        if (_plan is null || IsBusy) return;
        IsBusy = true;
        ProgressIndeterminate = false;
        ProgressActive = true;
        ProgressValue = 0;
        StatusText = L("Status_Syncing");
        ResetCts();

        var opts = BuildOptions();
        var dest = Destination;
        var plan = _plan;
        var token = _cts!.Token;
        var progress = new Progress<SyncProgress>(UpdateProgress);

        try
        {
            var result = await new SyncExecutor(opts).ExecuteAsync(plan, dest, progress, token);
            AddLog(Localizer.Instance.Format("Log_SyncResult",
                result.Copied, Fmt(result.CopiedBytes), result.Quarantined, Fmt(result.QuarantinedBytes), result.Errors.Count));
            foreach (var e in result.Errors.Take(10)) AddLog("  ! " + FormatSyncError(e));
            StatusText = result.Errors.Count == 0
                ? L("Status_SyncDone")
                : Localizer.Instance.Format("Status_SyncDoneErrors", result.Errors.Count);
            HasPlan = false;
            _plan = null; // consumed — re-analyze for a fresh run
        }
        catch (OperationCanceledException) { StatusText = L("Status_SyncCancelled"); AddLog(StatusText); }
        catch (Exception ex) { StatusText = L("Status_SyncError"); AddLog("ERROR: " + ex.Message); }
        finally { IsBusy = false; ProgressActive = false; SaveProfile(); }
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel() => _cts?.Cancel();

    void ResetCts()
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
    }

    SyncOptions BuildOptions() => new()
    {
        Comparison = ComparisonIndex switch
        {
            1 => ComparisonMode.NameSizeDate,
            2 => ComparisonMode.Hash,
            _ => ComparisonMode.NameSize
        },
        Deletion = DeletionIndex switch
        {
            1 => DeletionMode.Report,
            2 => DeletionMode.Quarantine,
            3 => DeletionMode.Mirror,
            _ => DeletionMode.AddOnly
        },
        AllPartsPresent = AllPartsPresent,
        DeleteDestOnlyFolders = DeleteDestOnly,
        MaxParallelCopies = ParallelValue,
        SkipExtensions = SkipJson
            ? new HashSet<string>(SyncOptions.DefaultSkipExtensions, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        ExcludedTopFolders = ExcludeTrash
            ? new HashSet<string>(SyncOptions.DefaultExcludedTopFolders, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    };

    void UpdateSummary(SyncPlan plan)
    {
        SummaryCopy = $"{plan.CopyCount}  ({Fmt(plan.CopyBytes)})";
        SummaryUnchanged = $"{plan.UnchangedCount}  ({Fmt(plan.UnchangedBytes)})";
        SummaryConflicts = plan.Conflicts.Count.ToString();

        var b = plan.CategorizeOrphans();
        SummaryJson = $"{b.ZoneJson.Count}  ({Fmt(b.ZoneJsonBytes)})";
        SummaryZoneMedia = $"{b.ZoneMedia.Count}  ({Fmt(b.ZoneMediaBytes)})";
        SummaryProtected = $"{b.DestOnly.Count}  ({Fmt(b.DestOnlyBytes)})";
    }

    void UpdateProgress(SyncProgress p)
    {
        ProgressValue = p.BytesTotal == 0 ? 100 : 100.0 * p.BytesDone / p.BytesTotal;
        double etaSecs = p.BytesPerSecond > 1 ? (p.BytesTotal - p.BytesDone) / p.BytesPerSecond : 0;
        var eta = TimeSpan.FromSeconds(Math.Max(0, etaSecs));
        string etaText = eta.TotalDays >= 1 ? $"{(int)eta.TotalDays}d {eta:hh\\:mm\\:ss}" : eta.ToString(@"hh\:mm\:ss");
        StatusText = $"{p.FilesDone}/{p.FilesTotal} · {Fmt(p.BytesDone)}/{Fmt(p.BytesTotal)} · {Fmt((long)p.BytesPerSecond)}/s · ETA {etaText}";
    }

    void AddLog(string message)
    {
        Log.Add(message);
        if (Log.Count > 500) Log.RemoveAt(0);
    }

    void LoadProfile()
    {
        var p = _profiles.Load();
        if (p is null) return;
        Destination = p.Destination;
        SkipJson = p.SkipJson;
        ExcludeTrash = p.ExcludeTrash;
        ComparisonIndex = Math.Clamp(p.ComparisonIndex, 0, 2);
        DeletionIndex = Math.Clamp(p.DeletionIndex, 0, 3);
        ParallelCopies = p.Parallel < 1 ? 2 : Math.Min(p.Parallel, 16);
        if (!string.IsNullOrWhiteSpace(p.Language)) Localizer.Instance.Language = p.Language;
        WindowWidth = p.WindowWidth;
        WindowHeight = p.WindowHeight;
        WindowMaximized = p.WindowMaximized;
        foreach (var s in p.Sources) Sources.Add(new SourceItem(s));
    }

    public void SaveProfile()
    {
        _profiles.Save(new SyncProfile
        {
            Sources = Sources.Select(s => s.InputPath).ToList(),
            Destination = Destination,
            SkipJson = SkipJson,
            ExcludeTrash = ExcludeTrash,
            ComparisonIndex = ComparisonIndex,
            DeletionIndex = DeletionIndex,
            Parallel = ParallelValue,
            Language = Localizer.Instance.Language,
            WindowWidth = WindowWidth,
            WindowHeight = WindowHeight,
            WindowMaximized = WindowMaximized
        });
    }

    static string FormatPlanProgress(PlanProgress p) => p.Kind switch
    {
        PlanProgressKind.ScanningSource => Localizer.Instance.Format("Log_ScanningSource", p.SourceIndex, p.SourceCount, p.SourcePath ?? ""),
        PlanProgressKind.ComparingDestination => L("Log_ComparingDest"),
        PlanProgressKind.ScanningOrphans => L("Log_ScanningOrphans"),
        _ => ""
    };

    static string FormatSyncError(SyncError e) => e.Kind switch
    {
        SyncErrorKind.Quarantine => Localizer.Instance.Format("Log_QuarantineError", e.RelPath, e.Message),
        _ => $"{e.RelPath}: {e.Message}"
    };

    static string FormatOverlap(PathOverlapResult overlap) => overlap.Kind switch
    {
        PathOverlapKind.SameDirectory => Localizer.Instance.Format("Error_OverlapSame", overlap.DestPath),
        PathOverlapKind.DestinationInsideSource => Localizer.Instance.Format("Error_OverlapDestInSrc", overlap.SourcePath),
        PathOverlapKind.SourceInsideDestination => Localizer.Instance.Format("Error_OverlapSrcInDest", overlap.SourcePath),
        _ => L("Status_InvalidPaths")
    };

    static string L(string key) => Localizer.Instance[key];
    static string Fmt(long bytes) => ByteFormat.Humanize(bytes);
}
