using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScallyWaagh.Core;

namespace ScallyWaagh.App;

public partial class ProcessRowViewModel(ProcessView view, bool pinned, bool approved) : ObservableObject
{
    public ProcessView View { get; } = view;
    public string Name => View.Name;
    public string Publisher => View.Publisher ?? "Unknown publisher";
    public string CategoryText => View.CategoryText;
    public string Reason => View.Reason;
    public string Metrics =>
        $"CPU {(View.CpuPercent is double c ? $"{c:0.#}%" : "Unknown")} · RAM {Format.Bytes(View.RamBytes)} · GPU {(View.GpuPercent is double g ? $"{g:0.#}%" : "Unknown")} · Disk Unknown · measured {View.SampledAt:T}";
    public string? WarningText => View.Warnings.Count == 0 ? null : string.Join(" ", View.Warnings);
    public bool CanClose => CleanupPolicy.ManualEligible(View) && !IsPinned;
    public bool CanPin => View.Category is ProcessCategory.UserApplication or ProcessCategory.OptionalBackground;
    public bool CanApprove => View.Category == ProcessCategory.UserApplication && View.Path is not null && !View.Path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
    [ObservableProperty] bool isPinned = pinned;
    [ObservableProperty] bool isApproved = approved;
    partial void OnIsPinnedChanged(bool value) => OnPropertyChanged(nameof(CanClose));
}

public partial class AllowlistItemViewModel(AllowlistEntry entry, bool enabled, Action changed) : ObservableObject
{
    public AllowlistEntry Entry { get; } = entry;
    public string Name => Entry.Name;
    public string Description => Entry.Description;
    [ObservableProperty] bool enabled = enabled;
    partial void OnEnabledChanged(bool value) => changed();
}

public partial class BackgroundAppsViewModel : ObservableObject
{
    readonly MainViewModel _main;
    Services S => _main.S;
    bool _loading;

    public ObservableCollection<ProcessRowViewModel> Rows { get; } = [];
    public ObservableCollection<AllowlistItemViewModel> Allowlist { get; } = [];
    public ObservableCollection<CleanupAction> LogItems { get; } = [];
    public ObservableCollection<string> Pinned { get; } = [];
    public ObservableCollection<ApprovedApp> Approved { get; } = [];
    public string AllowlistVersion => $"Built-in optional-apps list, version {BloatwareAllowlist.Version}. Matched by the app's protected install package, never by name alone.";

    [ObservableProperty] bool automaticEnabled;
    [ObservableProperty] CleanupMode mode;
    [ObservableProperty] bool relaunchAfterGame;
    [ObservableProperty] bool showAll;
    [ObservableProperty] bool isScanning;
    [ObservableProperty] string summary = "Press Scan to see what is running.";
    [ObservableProperty] string? message;

    IReadOnlyList<ProcessView> _views = [];

    public BackgroundAppsViewModel(MainViewModel main)
    {
        _main = main;
        Reload();
    }

    public void Reload()
    {
        _loading = true;
        var c = S.State.Cleanup;
        AutomaticEnabled = c.AutomaticEnabled;
        Mode = c.Mode;
        RelaunchAfterGame = c.RelaunchAfterGame;
        Allowlist.Clear();
        foreach (var e in BloatwareAllowlist.Entries) Allowlist.Add(new AllowlistItemViewModel(e, !c.DisabledAllowlistIds.Contains(e.Id), SaveAllowlist));
        Pinned.Clear();
        foreach (var p in c.PinnedApps.OrderBy(x => x)) Pinned.Add(p);
        Approved.Clear();
        foreach (var a in c.ApprovedApps) Approved.Add(a);
        LogItems.Clear();
        foreach (var a in S.CleanupLog.Load().Take(60)) LogItems.Add(a);
        _loading = false;
    }

    partial void OnAutomaticEnabledChanged(bool value)
    {
        if (_loading) return;
        S.State.Cleanup.AutomaticEnabled = value;
        if (value && S.State.Cleanup.Mode == CleanupMode.ObserveOnly) Mode = CleanupMode.RememberApprovedApps;
        S.Save();
        Message = value
            ? "Automatic Gaming Session Cleanup is on. Before each game it gracefully closes the optional apps ticked below and any apps you approved. Nothing else."
            : "Cleanup is off. ScallyWaagh! will not close anything automatically.";
    }

    partial void OnModeChanged(CleanupMode value)
    {
        if (_loading) return;
        S.State.Cleanup.Mode = value;
        if (value == CleanupMode.ObserveOnly && AutomaticEnabled) AutomaticEnabled = false;
        S.Save();
    }

    partial void OnRelaunchAfterGameChanged(bool value) { if (!_loading) { S.State.Cleanup.RelaunchAfterGame = value; S.Save(); } }
    partial void OnShowAllChanged(bool value) => Fill();

    void SaveAllowlist()
    {
        if (_loading) return;
        S.State.Cleanup.DisabledAllowlistIds = Allowlist.Where(a => !a.Enabled).Select(a => a.Entry.Id).ToHashSet();
        S.Save();
    }

    [RelayCommand]
    async Task Scan()
    {
        IsScanning = true;
        var games = _main.Games.Select(g => g.Game).ToList();
        _views = await Task.Run(() => S.BackgroundApps.Scan(games));
        IsScanning = false;
        Fill();
    }

    void Fill()
    {
        var c = S.State.Cleanup;
        Rows.Clear();
        var shown = _views
            .Where(v => ShowAll || v.Category is ProcessCategory.UserApplication or ProcessCategory.OptionalBackground)
            .GroupBy(v => (v.Name, v.Category)).Select(g => g.OrderByDescending(v => v.HasWindow).ThenByDescending(v => v.RamBytes).First())
            .OrderBy(v => v.Category).ThenByDescending(v => v.RamBytes);
        foreach (var v in shown) Rows.Add(new ProcessRowViewModel(v, CleanupPolicy.IsPinned(v, c, null), CleanupPolicy.IsApproved(v, c)));
        var byCat = _views.GroupBy(v => v.Category).ToDictionary(g => g.Key, g => g.Count());
        Summary = $"{_views.Count} processes measured at {DateTime.Now:T}: {byCat.GetValueOrDefault(ProcessCategory.UserApplication)} your apps, " +
                  $"{byCat.GetValueOrDefault(ProcessCategory.OptionalBackground)} optional apps, {byCat.GetValueOrDefault(ProcessCategory.GameDependency)} game/launcher/driver, " +
                  $"{byCat.GetValueOrDefault(ProcessCategory.Protected)} protected, {byCat.GetValueOrDefault(ProcessCategory.Unknown)} unknown (left alone).";
    }

    [RelayCommand]
    async Task Close(ProcessRowViewModel? row)
    {
        if (row is null || !row.CanClose) return;
        var lines = new List<string> { $"{row.Name} ({row.Publisher})", row.Metrics };
        if (row.WarningText is not null) lines.Add($"Warning: {row.WarningText}");
        lines.Add("Unsaved work: the app is asked to close like pressing its X. If it asks to save, it stays open and nothing is lost.");
        if (!MainViewModel.Confirm($"Close {row.Name}?", "ScallyWaagh! never force-closes apps.", lines, ok: "Close gracefully")) return;
        var action = await Task.Run(() => S.BackgroundApps.CloseGracefully(row.View, null));
        S.CleanupLog.Add([action]);
        Message = $"{row.Name}: {action.Result}. {action.Reason}";
        Reload();
        await Scan();
    }

    [RelayCommand]
    void TogglePin(ProcessRowViewModel? row)
    {
        if (row is null) return;
        var set = S.State.Cleanup.PinnedApps;
        if (!set.Remove(row.Name)) set.Add(row.Name);
        row.IsPinned = set.Contains(row.Name);
        S.Save();
        Reload();
    }

    [RelayCommand]
    void ToggleApprove(ProcessRowViewModel? row)
    {
        if (row?.View.Path is null || !row.CanApprove) return;
        var list = S.State.Cleanup.ApprovedApps;
        var existing = list.FirstOrDefault(a => string.Equals(a.ExePath, row.View.Path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) list.Remove(existing);
        else
        {
            if (!MainViewModel.Confirm($"Close {row.Name} automatically before games?",
                    "From now on, when Gaming Session Cleanup is on, this exact app is asked to close before each game. You can undo this any time.",
                    row.WarningText is null ? null : [$"Warning: {row.WarningText}"], ok: "Approve")) return;
            list.Add(new ApprovedApp(row.View.Path, row.Name, row.View.Publisher));
            if (S.State.Cleanup.Mode != CleanupMode.RememberApprovedApps) { S.State.Cleanup.Mode = CleanupMode.RememberApprovedApps; }
        }
        row.IsApproved = existing is null;
        S.Save();
        Reload();
    }

    [RelayCommand]
    void RemoveApproved(ApprovedApp? app)
    {
        if (app is null) return;
        S.State.Cleanup.ApprovedApps.Remove(app);
        S.Save();
        Reload();
    }

    [RelayCommand]
    void Unpin(string? name)
    {
        if (name is null) return;
        S.State.Cleanup.PinnedApps.Remove(name);
        S.Save();
        Reload();
    }

    [RelayCommand]
    void DisableNow()
    {
        AutomaticEnabled = false;
        Mode = CleanupMode.ObserveOnly;
    }

    [RelayCommand]
    void ClearLog()
    {
        if (!MainViewModel.Confirm("Clear the cleanup log?", "This deletes the local record of what was closed and skipped. It cannot be undone.", ok: "Clear")) return;
        S.CleanupLog.Clear();
        Reload();
    }
}
