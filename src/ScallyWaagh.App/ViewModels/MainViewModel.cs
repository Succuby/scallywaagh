using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;
using ScallyWaagh.Windows;

namespace ScallyWaagh.App;

public partial class MainViewModel : ObservableObject
{
    public Services S { get; }
    readonly DispatcherTimer _runningTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    bool _runningCheckBusy;

    public LibraryViewModel Library { get; }
    public SettingsViewModel Settings { get; }
    public SystemViewModel SystemPage { get; }
    public HistoryViewModel History { get; }
    public AboutViewModel About { get; }

    public ObservableCollection<GameRowViewModel> Games { get; } = [];

    [ObservableProperty] object? currentPage;
    [ObservableProperty] string nav = "library";
    [ObservableProperty] bool isScanning;
    [ObservableProperty] string statusText = "Starting...";
    [ObservableProperty] SystemSnapshot snapshot = SystemSnapshot.Empty("Not scanned yet.");
    [ObservableProperty] GamePageViewModel? currentGame;

    public MainViewModel(Services services)
    {
        S = services;
        Library = new LibraryViewModel(this);
        Settings = new SettingsViewModel(this);
        SystemPage = new SystemViewModel(this);
        History = new HistoryViewModel(this);
        About = new AboutViewModel();
        CurrentPage = Library;
        _runningTimer.Tick += async (_, _) => await RefreshRunningAsync();
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(ScanSystemAsync(), ScanGamesAsync());
        _runningTimer.Start();
    }

    public async Task ScanSystemAsync()
    {
        StatusText = "Scanning hardware and displays...";
        Snapshot = await Task.Run(() =>
        {
            try { return S.SystemProbe.Scan(); }
            catch (Exception ex) { Log.Error("System scan", ex); return SystemSnapshot.Empty($"Hardware scan failed: {ex.Message}"); }
        });
        SystemPage.Refresh();
        CurrentGame?.OnSystemChanged();
        UpdateStatus();
    }

    public async Task ScanGamesAsync()
    {
        IsScanning = true;
        StatusText = "Finding your games...";
        var state = S.State;
        var ctx = new DiscoveryContext(state.ScanFolders.ToList(), state.ManualGames.ToList(), state.ScanDefaultGameFolders);
        var rows = await Task.Run(() =>
        {
            var result = S.Discovery.Discover(ctx);
            var snapshot = SafeSnapshot();
            return (result, rows: result.Games.Select(g => GameRowViewModel.Create(g, S.Adapters, snapshot)).ToList());
        });
        Games.Clear();
        foreach (var r in rows.rows) Games.Add(r);
        Library.Refresh(rows.result.Warnings);
        History.Refresh();
        IsScanning = false;
        UpdateStatus();
    }

    void UpdateStatus()
    {
        var supported = Games.Count(g => g.Status == SupportStatus.AutoOptimizationSupported);
        StatusText = IsScanning ? "Finding your games..." : $"{Games.Count} games · {supported} auto-supported · scanned {Snapshot.ScannedAt:t}";
    }

    static IReadOnlyList<ProcessMonitor.ProcessEntry> SafeSnapshot()
    {
        try { return ProcessMonitor.Snapshot(); } catch { return []; }
    }

    async Task RefreshRunningAsync()
    {
        if (_runningCheckBusy || Games.Count == 0) return;
        _runningCheckBusy = true;
        try
        {
            var list = Games.ToList();
            var states = await Task.Run(() =>
            {
                var snap = SafeSnapshot();
                return list.Select(r => ProcessMonitor.IsRunningIn(snap, r.Game, r.Adapter?.ProcessNames ?? [])).ToList();
            });
            for (int i = 0; i < list.Count; i++) list[i].IsRunning = states[i];
            CurrentGame?.SyncRunning();
        }
        finally { _runningCheckBusy = false; }
    }

    [RelayCommand]
    void Navigate(string page)
    {
        Nav = page;
        switch (page)
        {
            case "library": CurrentPage = Library; break;
            case "optimization":
                if (CurrentGame is null)
                {
                    var last = Games.FirstOrDefault(g => g.Game.Id == S.State.LastOpenedGameId)
                               ?? Games.FirstOrDefault(g => g.Status == SupportStatus.AutoOptimizationSupported) ?? Games.FirstOrDefault();
                    if (last is null) { CurrentPage = Library; Nav = "library"; return; }
                    OpenGame(last);
                    return;
                }
                CurrentPage = CurrentGame;
                break;
            case "system": SystemPage.Refresh(); CurrentPage = SystemPage; break;
            case "history": History.Refresh(); CurrentPage = History; break;
            case "settings": CurrentPage = Settings; break;
            case "about": CurrentPage = About; break;
        }
    }

    [RelayCommand]
    public void OpenGame(GameRowViewModel? row)
    {
        if (row is null) return;
        if (CurrentGame?.Row != row) CurrentGame = new GamePageViewModel(this, row);
        else CurrentGame.Reload();
        S.State.LastOpenedGameId = row.Game.Id;
        S.Save();
        Nav = "optimization";
        CurrentPage = CurrentGame;
    }

    public void PreferencesChanged() => CurrentGame?.Recompute();

    public GameRowViewModel? RowFor(string gameId) => Games.FirstOrDefault(g => g.Game.Id == gameId);

    public static bool Confirm(string title, string message, IEnumerable<string>? lines = null, string ok = "Confirm", string cancel = "Cancel")
    {
        var dlg = new ConfirmDialog(title, message, lines?.ToList() ?? [], ok, cancel) { Owner = Application.Current.MainWindow };
        return dlg.ShowDialog() == true;
    }
}

public partial class GameRowViewModel : ObservableObject
{
    public required GameInstallation Game { get; init; }
    public IGameAdapter? Adapter { get; init; }
    public AdapterProbe? Probe { get; init; }
    public ConfigLocator.ConfigHint? Hint { get; init; }
    public SupportStatus Status { get; init; }
    public string StatusText => SupportStatusText.Label(Status);
    public string StatusDetail { get; init; } = "";
    public string Initials => string.Concat(Game.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    public bool IsSupported => Status == SupportStatus.AutoOptimizationSupported;

    [ObservableProperty] bool isRunning;
    public string RunningText => IsRunning ? "Running" : "Closed";
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(RunningText));

    public static GameRowViewModel Create(GameInstallation g, IAdapterRegistry adapters, IReadOnlyList<ProcessMonitor.ProcessEntry> snapshot)
    {
        var adapter = adapters.Resolve(g);
        AdapterProbe? probe = null;
        ConfigLocator.ConfigHint? hint = null;
        SupportStatus status;
        string detail;
        if (adapter is not null)
        {
            try { probe = adapter.Probe(); } catch (Exception ex) { probe = new AdapterProbe(false, "", ex.Message); }
            status = probe.ConfigFound ? SupportStatus.AutoOptimizationSupported : SupportStatus.ManualGuidanceOnly;
            detail = probe.ConfigFound ? $"Verified adapter: {adapter.VerifiedAgainst}" : probe.Message;
        }
        else
        {
            hint = ConfigLocator.Find(g);
            if (hint is not null && !hint.Location.StartsWith('('))
            {
                status = SupportStatus.ConfigLocated;
                detail = $"{hint.Engine} settings found (read-only). No verified adapter yet, so ScallyWaagh! gives manual steps.";
            }
            else
            {
                status = SupportStatus.Discovered;
                detail = "No verified adapter yet. ScallyWaagh! gives manual steps for the game's own options.";
            }
        }
        return new GameRowViewModel
        {
            Game = g, Adapter = status == SupportStatus.AutoOptimizationSupported ? adapter : adapter, Probe = probe, Hint = hint,
            Status = status, StatusDetail = detail,
            IsRunning = ProcessMonitor.IsRunningIn(snapshot, g, adapter?.ProcessNames ?? []),
        };
    }
}
