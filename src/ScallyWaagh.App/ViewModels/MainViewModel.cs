using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;
using ScallyWaagh.Windows;

namespace ScallyWaagh.App;

public partial class MainViewModel : ObservableObject
{
    public Services S { get; }
    readonly DispatcherTimer _runningTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    bool _runningCheckBusy;
    readonly Dictionary<string, bool> _wasRunning = [];
    readonly Dictionary<string, SessionMonitor> _monitors = [];
    readonly Dictionary<string, DateTimeOffset> _cleanupRanAt = [];

    public LibraryViewModel Library { get; }
    public SettingsViewModel Settings { get; }
    public SystemViewModel SystemPage { get; }
    public HistoryViewModel History { get; }
    public BackgroundAppsViewModel BackgroundPage { get; }
    public AboutViewModel About { get; }

    public ObservableCollection<GameRowViewModel> Games { get; } = [];

    [ObservableProperty] object? currentPage;
    [ObservableProperty] string nav = "library";
    [ObservableProperty] bool isScanning;
    [ObservableProperty] string statusText = "Starting...";
    [ObservableProperty] SystemSnapshot snapshot = SystemSnapshot.Empty("Not scanned yet.");
    [ObservableProperty] GamePageViewModel? currentGame;
    [ObservableProperty] string? banner;

    public MainViewModel(Services services)
    {
        S = services;
        Library = new LibraryViewModel(this);
        Settings = new SettingsViewModel(this);
        SystemPage = new SystemViewModel(this);
        History = new HistoryViewModel(this);
        BackgroundPage = new BackgroundAppsViewModel(this);
        About = new AboutViewModel();
        CurrentPage = Library;
        _runningTimer.Tick += async (_, _) => await RefreshRunningAsync();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public async Task InitializeAsync(bool allowOnboarding = true)
    {
        await Task.WhenAll(ScanSystemAsync(), ScanGamesAsync());
        _runningTimer.Start();
        if (allowOnboarding && !S.State.OnboardingDone) ShowOnboarding();
    }

    public void ShowOnboarding()
    {
        var dlg = new OnboardingDialog(S.State.Cleanup.AutomaticEnabled, S.State.Adaptive.Enabled) { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() == true)
        {
            S.State.Cleanup.AutomaticEnabled = dlg.CleanupEnabled;
            if (dlg.CleanupEnabled && S.State.Cleanup.Mode == CleanupMode.ObserveOnly) S.State.Cleanup.Mode = CleanupMode.RememberApprovedApps;
            S.State.Adaptive.Enabled = dlg.AdaptiveEnabled;
            if (dlg.CleanImage) S.State.Preferences.ApplyCleanImageSet();
        }
        S.State.OnboardingDone = true;
        S.Save();
        Settings.Reload();
        BackgroundPage.Reload();
        PreferencesChanged();
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            await ScanSystemAsync();
            Banner = $"Display settings changed ({DateTime.Now:t}). Recommendations were recalculated for the new display mode; nothing was written to any game.";
        });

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
        var updated = new List<string>();
        foreach (var r in rows.rows)
        {
            if (r.Game.Version is string v)
            {
                if (state.KnownVersions.TryGetValue(r.Game.Id, out var old) && old != v) { r.UpdatedSinceLastScan = true; updated.Add(r.Game.Name); }
                state.KnownVersions[r.Game.Id] = v;
            }
            Games.Add(r);
            _wasRunning[r.Game.Id] = r.IsRunning;
        }
        S.Save();
        Library.Refresh(rows.result.Warnings);
        History.Refresh();
        IsScanning = false;
        if (updated.Count > 0)
            Banner = $"Updated since last time: {string.Join(", ", updated)}. Their recommendations were rebuilt; check the preview before applying.";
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
            for (int i = 0; i < list.Count; i++)
            {
                var row = list[i];
                var was = _wasRunning.GetValueOrDefault(row.Game.Id);
                row.IsRunning = states[i];
                _wasRunning[row.Game.Id] = states[i];
                if (!was && states[i]) await OnGameStarted(row);
                else if (was && !states[i]) await OnGameExited(row);
            }
            CurrentGame?.SyncRunning();
        }
        finally { _runningCheckBusy = false; }
    }

    async Task OnGameStarted(GameRowViewModel row)
    {
        Log.Info($"{row.Game.Name} started");
        // Cleanup: skip if it already ran for this launch via the Play button.
        if (S.State.Cleanup.AutomaticEnabled && !(_cleanupRanAt.TryGetValue(row.Game.Id, out var at) && DateTimeOffset.Now - at < TimeSpan.FromMinutes(2)))
            await RunCleanupAsync(row);
        if (S.State.Adaptive.Enabled && !_monitors.ContainsKey(row.Game.Id))
            _monitors[row.Game.Id] = new SessionMonitor(row.Game, row.Adapter?.ProcessNames ?? []);
    }

    async Task OnGameExited(GameRowViewModel row)
    {
        Log.Info($"{row.Game.Name} exited");
        if (S.State.Cleanup.RelaunchAfterGame && S.Cleanup.LastClosed.Count > 0)
        {
            var results = await Task.Run(() => S.Cleanup.RelaunchClosed(row.Game.Name));
            BackgroundPage.Reload();
            Banner = $"{row.Game.Name} closed. Reopened {results.Count(r => r.Result == "relaunched")} app(s) closed for it (unsaved state from before is not restored).";
        }
        if (_monitors.Remove(row.Game.Id, out var monitor))
        {
            monitor.Dispose();
            await FinishSessionAsync(row, monitor);
        }
        CurrentGame?.Reload();
    }

    async Task FinishSessionAsync(GameRowViewModel row, SessionMonitor monitor)
    {
        var profile = S.State.ProfileFor(row.Game.Id);
        var display = Snapshot.Displays.FirstOrDefault(d => d.DeviceName == profile.SelectedDisplay) ?? Snapshot.PrimaryDisplay;
        string? fingerprint = null;
        if (row.IsSupported) { try { fingerprint = row.Adapter!.CurrentFingerprint(); } catch { } }
        var session = SessionRecord.From(row.Game.Id, row.Game.Name, monitor.Start, DateTimeOffset.Now, monitor.Samples, profile,
            display?.Current?.ToString(), Snapshot.Power.OnAc, row.Game.Version, fingerprint, Snapshot.Memory.TotalBytes);
        S.Sessions.Add(session, S.State.Adaptive.RetentionDays);

        if (!row.IsSupported || row.Adapter is null)
        {
            Banner = $"{row.Game.Name}: session of {session.Duration.TotalMinutes:0} min recorded. No verified adapter, so no automatic proposal.";
            return;
        }
        var adapter = row.Adapter;
        var result = await Task.Run(() =>
        {
            var current = adapter.ReadCurrent();
            var previous = S.Sessions.Proposals().GetValueOrDefault(row.Game.Id);
            return AdaptiveAdvisor.Advise(session, adapter.Settings, current, profile, display?.Current?.ToString(), row.Game.Version,
                adapter.CurrentFingerprint(), previous, profile.LastAdaptiveAccepted);
        });
        if (result.Proposal is not null) S.Sessions.SetProposal(row.Game.Id, result.Proposal);
        Banner = result.Proposal is null
            ? $"{row.Game.Name}: session recorded. {result.Explanation}"
            : $"{row.Game.Name}: a next-session suggestion is ready on its page. {result.Explanation}";
    }

    public async Task<CleanupSummary?> RunCleanupAsync(GameRowViewModel row)
    {
        var games = Games.Select(g => g.Game).ToList();
        var summary = await Task.Run(() => S.Cleanup.RunForGame(row.Game, games, S.State.Cleanup));
        _cleanupRanAt[row.Game.Id] = DateTimeOffset.Now;
        if (summary is not null)
        {
            Banner = $"Gaming Session Cleanup for {row.Game.Name}: {summary.Text}";
            BackgroundPage.Reload();
        }
        return summary;
    }

    /// <summary>Runs the opt-in cleanup first, then starts the game through its launcher.</summary>
    [RelayCommand]
    async Task Launch(GameRowViewModel? row)
    {
        if (row is null) return;
        if (row.IsRunning) { Banner = $"{row.Game.Name} is already running."; return; }
        if (S.State.Cleanup.AutomaticEnabled) await RunCleanupAsync(row);
        try
        {
            if (row.Game.Source == "Steam" && row.Game.ExternalId is not null)
                Process.Start(new ProcessStartInfo($"steam://rungameid/{row.Game.ExternalId}") { UseShellExecute = true });
            else if (LauncherFor(row.Game) is { } launcher)
            {
                // These games sign in through their launcher, so open it rather than starting the game exe directly.
                Process.Start(new ProcessStartInfo(launcher.Exe) { UseShellExecute = true });
                Banner = $"Opened {launcher.Name}. Press Play there to start {row.Game.Name}." + (S.State.Cleanup.AutomaticEnabled ? " Cleanup already ran." : "");
                return;
            }
            else if (row.Game.ExecutablePath is not null)
                Process.Start(new ProcessStartInfo(row.Game.ExecutablePath) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(row.Game.ExecutablePath) });
            else { Banner = $"No executable known for {row.Game.Name}; start it from its launcher."; return; }
            Banner = $"Starting {row.Game.Name}…" + (S.State.Cleanup.AutomaticEnabled ? "" : " (Gaming Session Cleanup is off.)");
        }
        catch (Exception ex) { Banner = $"Could not start {row.Game.Name}: {ex.Message}"; }
    }

    static (string Name, string Exe)? LauncherFor(GameInstallation g)
    {
        string? exe = g.Source switch
        {
            "Battle.net" => new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Battle.net", "Battle.net Launcher.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Battle.net", "Battle.net.exe"),
            }.FirstOrDefault(File.Exists),
            "Firestorm" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Firestorm Launcher", "FirestormLauncher.exe") is var f && File.Exists(f) ? f : null,
            _ => null
        };
        return exe is null ? null : (g.Source == "Firestorm" ? "the Firestorm Launcher" : "Battle.net", exe);
    }

    [RelayCommand]
    void DismissBanner() => Banner = null;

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
            case "background": BackgroundPage.Reload(); CurrentPage = BackgroundPage; BackgroundPage.ScanCommand.Execute(null); break;
            case "system": SystemPage.Refresh(); CurrentPage = SystemPage; break;
            case "history": History.Refresh(); CurrentPage = History; break;
            case "settings": Settings.Reload(); CurrentPage = Settings; break;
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
    public bool UpdatedSinceLastScan { get; set; }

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
            Game = g, Adapter = adapter, Probe = probe, Hint = hint, Status = status, StatusDetail = detail,
            IsRunning = ProcessMonitor.IsRunningIn(snapshot, g, adapter?.ProcessNames ?? []),
        };
    }
}
