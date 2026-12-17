using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using ScallyWaagh.Changes;
using ScallyWaagh.Core;

namespace ScallyWaagh.App;

public partial class EffectPreferenceViewModel : ObservableObject
{
    readonly Action _changed;
    public EffectInfo Info { get; }
    public string Label => Info.Label;
    public string Description => Info.Description;
    public string? ComfortNote => Info.ComfortNote;
    public bool AllowsAlwaysOn => Info.AllowsAlwaysOn;
    [ObservableProperty] EffectChoice choice;

    public EffectPreferenceViewModel(EffectInfo info, EffectChoice initial, Action changed)
    {
        Info = info;
        choice = initial;
        _changed = changed;
    }

    partial void OnChoiceChanged(EffectChoice value) => _changed();
}

public partial class SettingsViewModel : ObservableObject
{
    readonly MainViewModel _main;
    Services S => _main.S;

    public ObservableCollection<EffectPreferenceViewModel> Effects { get; } = [];
    public ObservableCollection<string> ScanFolders { get; } = [];
    [ObservableProperty] bool scanDefaultFolders;
    [ObservableProperty] string? message;
    public string DataFolder => Log.Redact(S.Paths.Root);

    [ObservableProperty] bool adaptiveEnabled;
    [ObservableProperty] int retentionDays;
    [ObservableProperty] string sessionsText = "";
    public IReadOnlyList<int> RetentionOptions { get; } = [7, 30, 90];
    bool _loading;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        LoadEffects();
        foreach (var f in S.State.ScanFolders) ScanFolders.Add(f);
        scanDefaultFolders = S.State.ScanDefaultGameFolders;
        Reload();
    }

    public void Reload()
    {
        _loading = true;
        AdaptiveEnabled = S.State.Adaptive.Enabled;
        RetentionDays = S.State.Adaptive.RetentionDays;
        var n = S.Sessions.Sessions().Count;
        SessionsText = n == 0 ? "No play sessions stored." : $"{n} play session(s) stored on this PC.";
        LoadEffects();
        _loading = false;
    }

    partial void OnAdaptiveEnabledChanged(bool value)
    {
        if (_loading) return;
        S.State.Adaptive.Enabled = value;
        S.Save();
        Message = value
            ? "Adaptive optimization is on. It starts measuring the next time a game starts (read-only)."
            : "Adaptive optimization is off. No more measurements are collected; stored ones stay until you delete them.";
    }

    partial void OnRetentionDaysChanged(int value)
    {
        if (_loading) return;
        S.State.Adaptive.RetentionDays = value;
        S.Save();
        S.Sessions.Prune(value);
        Reload();
    }

    [RelayCommand]
    void DeleteSessions()
    {
        if (!MainViewModel.Confirm("Delete play history?", "Deletes every stored session measurement and pending suggestion on this PC. This cannot be undone.", ok: "Delete")) return;
        S.Sessions.DeleteAll();
        Reload();
        _main.CurrentGame?.Reload();
        Message = "Play history deleted.";
    }

    [RelayCommand]
    void ShowWelcome() => _main.ShowOnboarding();

    /// <summary>Zips logs, settings and history with the Windows user name removed, for sharing in a bug report.</summary>
    [RelayCommand]
    void ExportDiagnostics()
    {
        var dlg = new SaveFileDialog { FileName = $"ScallyWaagh-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.zip", Filter = "Zip file|*.zip" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
            using var zip = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create);
            void Add(string path, string name)
            {
                if (!File.Exists(path)) return;
                var e = zip.CreateEntry(name);
                using var w = new StreamWriter(e.Open());
                w.Write(Log.Redact(File.ReadAllText(path)).Replace(Environment.UserName, "<user>", StringComparison.OrdinalIgnoreCase));
            }
            Add(S.Paths.StateFile, "state.json");
            Add(S.Paths.HistoryFile, "history.json");
            Add(Path.Combine(S.Paths.Root, "cleanup-log.json"), "cleanup-log.json");
            Add(Path.Combine(S.Paths.Root, "sessions.json"), "sessions.json");
            foreach (var log in Directory.EnumerateFiles(S.Paths.LogsFolder, "*.log").OrderByDescending(f => f).Take(7))
                Add(log, "logs/" + Path.GetFileName(log));
            var report = new StringBuilder();
            var snap = _main.Snapshot;
            report.AppendLine($"ScallyWaagh! {Assembly.GetExecutingAssembly().GetName().Version}");
            report.AppendLine($"Windows {snap.Os.ProductName} {snap.Os.DisplayVersion} build {snap.Os.Build}");
            report.AppendLine($"CPU {snap.Cpu.Name}; GPU {string.Join(", ", snap.Gpus.Select(g => g.Name))}; RAM {Format.Bytes(snap.Memory.TotalBytes)}");
            foreach (var d in snap.Displays) report.AppendLine($"Display {d.Title}: {d.Current} preferred {d.Preferred}");
            foreach (var g in _main.Games) report.AppendLine($"Game {g.Game.Name} [{g.Game.Source}] {g.StatusText} v{g.Game.Version}");
            var r = zip.CreateEntry("report.txt");
            using (var w = new StreamWriter(r.Open())) w.Write(Log.Redact(report.ToString()));
            Message = $"Diagnostics saved to {Log.Redact(dlg.FileName)}. Your Windows user name was removed. Nothing was sent anywhere.";
        }
        catch (Exception ex) { Message = $"Could not export diagnostics: {ex.Message}"; }
    }

    void LoadEffects()
    {
        Effects.Clear();
        foreach (var e in EffectCatalog.All)
            Effects.Add(new EffectPreferenceViewModel(e, S.State.Preferences.GlobalChoice(e.Id), () => OnEffectChanged()));
    }

    void OnEffectChanged()
    {
        if (_loading) return;
        foreach (var e in Effects)
        {
            if (e.Choice == EffectChoice.NoPreference) S.State.Preferences.Global.Remove(e.Info.Id);
            else S.State.Preferences.Global[e.Info.Id] = e.Choice;
        }
        S.Save();
        _main.PreferencesChanged();
        Message = "Saved. Nothing is written to any game until you apply; each supported game now shows these as pending changes.";
    }

    [RelayCommand]
    void CleanImage()
    {
        S.State.Preferences.ApplyCleanImageSet();
        S.Save();
        LoadEffects();
        _main.PreferencesChanged();
        Message = "Clean image set: motion blur, film grain, chromatic aberration, vignette and lens dirt are now Always off. Change any of them below.";
    }

    [RelayCommand]
    void ClearAll()
    {
        S.State.Preferences.Global.Clear();
        S.Save();
        LoadEffects();
        _main.PreferencesChanged();
        Message = "All preferences cleared. ScallyWaagh! decides these effects as usual again.";
    }

    /// <summary>Applies only the Personal Preference changes to every supported, closed game, with one combined preview.</summary>
    [RelayCommand]
    async Task ApplyToAllGames()
    {
        var plans = new List<(GameRowViewModel Row, Dictionary<string, string> Changes, List<string> Lines)>();
        var skipped = new List<string>();
        foreach (var row in _main.Games.Where(g => g.IsSupported && g.Adapter is not null))
        {
            if (row.IsRunning) { skipped.Add($"{row.Game.Name} (running, stays pending)"); continue; }
            try
            {
                var current = row.Adapter!.ReadCurrent();
                var profile = S.State.ProfileFor(row.Game.Id);
                var rec = S.Engine.Recommend(new RecommendationInput(row.Game, row.Adapter.Settings, current, profile, S.State.Preferences,
                    _main.Snapshot, _main.Snapshot.PrimaryDisplay));
                var items = rec.Items.Where(i => i.IsChange && i.Source == RecommendationSource.Preference).ToList();
                if (items.Count > 0)
                    plans.Add((row, items.ToDictionary(i => i.Setting.Id, i => i.Proposed!),
                        items.Select(i => $"{row.Game.Name} · {i.Setting.Label}: {i.CurrentLabel} → {i.ProposedLabel}").ToList()));
            }
            catch (Exception ex) { skipped.Add($"{row.Game.Name} ({ex.Message})"); }
        }
        if (plans.Count == 0)
        {
            Message = skipped.Count == 0 ? "Every supported game already matches your preferences." : $"Nothing applied. Skipped: {string.Join("; ", skipped)}";
            return;
        }
        var lines = plans.SelectMany(p => p.Lines).Concat(skipped.Select(s => $"Skipped: {s}"));
        if (!MainViewModel.Confirm("Apply your preferences to all supported games?", "Each game gets its own backup first. Running games are skipped.", lines, ok: "Apply to all")) return;

        var results = new List<string>();
        foreach (var (row, changes, _) in plans)
        {
            var r = await Task.Run(() => S.Changes.Apply(row.Game, row.Adapter!, changes));
            results.Add($"{row.Game.Name}: {r.Message}");
        }
        _main.CurrentGame?.Reload();
        _main.History.Refresh();
        Message = string.Join("\n", results);
    }

    [RelayCommand]
    async Task AddFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Choose a folder that contains game folders" };
        if (dlg.ShowDialog() != true) return;
        if (!S.State.ScanFolders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            S.State.ScanFolders.Add(dlg.FolderName);
            ScanFolders.Add(dlg.FolderName);
            S.Save();
            await _main.ScanGamesAsync();
        }
    }

    [RelayCommand]
    async Task RemoveFolder(string? folder)
    {
        if (folder is null) return;
        S.State.ScanFolders.RemoveAll(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase));
        ScanFolders.Remove(folder);
        S.Save();
        await _main.ScanGamesAsync();
    }

    async partial void OnScanDefaultFoldersChanged(bool value)
    {
        S.State.ScanDefaultGameFolders = value;
        S.Save();
        await _main.ScanGamesAsync();
    }

    [RelayCommand]
    void OpenDataFolder() => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{S.Paths.Root}\"") { UseShellExecute = true });
}

public sealed record DisplayCard(string Title, bool IsPrimary, IReadOnlyList<Fact> Facts);

public partial class SystemViewModel(MainViewModel main) : ObservableObject
{
    public ObservableCollection<Fact> Facts { get; } = [];
    public ObservableCollection<DisplayCard> DisplayCards { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public ObservableCollection<WindowsCheck> Checks { get; } = [];
    [ObservableProperty] string scannedAt = "";

    [RelayCommand]
    void OpenSettings(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    public void Refresh()
    {
        var s = main.Snapshot;
        ScannedAt = $"Scanned {s.ScannedAt:g}. Read-only: nothing on your PC was changed.";
        Facts.Clear();
        Facts.Add(new("Processor", $"{Format.Or(s.Cpu.Name)} · {Format.Or(s.Cpu.Cores)} cores · {Format.Or(s.Cpu.LogicalProcessors)} threads"));
        foreach (var g in s.Gpus)
            Facts.Add(new("Graphics", $"{Format.Or(g.Name)} · VRAM {Format.Bytes(g.DedicatedVramBytes)} · driver {Format.Or(g.DriverVersion)} · integrated: {Format.Tri(g.IsIntegrated)}"));
        if (s.Gpus.Count == 0) Facts.Add(new("Graphics", "Unknown"));
        Facts.Add(new("Memory", $"{Format.Bytes(s.Memory.TotalBytes)} total · {Format.Bytes(s.Memory.AvailableBytes)} free at scan time"));
        Facts.Add(new("Windows", $"{Format.Or(s.Os.ProductName)} {s.Os.DisplayVersion} (build {Format.Or(s.Os.Build)})"));
        Facts.Add(new("Power", $"On mains power: {Format.Tri(s.Power.OnAc)} · battery: {Format.Tri(s.Power.HasBattery)}{(s.Power.BatteryPercent is int p ? $" ({p}%)" : "")}"));
        foreach (var d in s.Drives) Facts.Add(new($"Drive {d.Name}", $"{Format.Bytes(d.FreeBytes)} free of {Format.Bytes(d.TotalBytes)} · type: {Format.Or(d.Kind)}"));

        DisplayCards.Clear();
        foreach (var d in s.Displays)
        {
            DisplayCards.Add(new DisplayCard(d.Title, d.IsPrimary,
            [
                new("Desktop mode (current)", d.Current?.ToString() ?? "Unknown"),
                new("Native / preferred mode", d.Preferred?.ToString() ?? "Unknown"),
                new("Refresh rates at current resolution", string.Join(", ", d.RefreshRatesAtCurrentResolution.Select(r => $"{r} Hz")) is { Length: > 0 } rr ? rr : "Unknown"),
                new("Resolutions available", d.Modes.Count == 0 ? "Unknown" : string.Join(", ", d.Modes.Select(m => m.Resolution).Distinct().Take(12)) + (d.Modes.Select(m => m.Resolution).Distinct().Count() > 12 ? "…" : "")),
                new("Scaling", Format.Or(d.ScalePercent, "%")),
                new("HDR supported / on", $"{Format.Tri(d.HdrSupported)} / {Format.Tri(d.HdrEnabled)}"),
                new("Bits per colour", Format.Or(d.BitsPerColor)),
                new("Orientation", Format.Or(d.Orientation)),
                new("Variable refresh (VRR)", "Unknown"),
                new("Graphics adapter", Format.Or(d.AdapterName)),
            ]));
        }
        Warnings.Clear();
        foreach (var w in s.Warnings) Warnings.Add(w);
        Checks.Clear();
        foreach (var c in main.S.WindowsProbe.Check(s)) Checks.Add(c);
    }

    [RelayCommand]
    async Task Rescan() => await main.ScanSystemAsync();
}

public sealed record HistoryRow(BackupRecord Record, string Title, string Detail, string StatusText, bool CanRestore);

public partial class HistoryViewModel(MainViewModel main) : ObservableObject
{
    public ObservableCollection<HistoryRow> Items { get; } = [];
    [ObservableProperty] string? message;

    public void Refresh()
    {
        Items.Clear();
        foreach (var r in main.S.History.Load().OrderByDescending(r => r.CreatedAt))
        {
            var detail = string.Join(" · ", r.Applied.Select(a => $"{r.Labels.GetValueOrDefault(a.Key, a.Key)} → {a.Value}"));
            var status = r.Status switch
            {
                ChangeStatus.Applied => "Applied",
                ChangeStatus.Restored => $"Restored {r.RestoredAt:g}",
                ChangeStatus.RolledBack => "Failed, rolled back",
                _ => r.Status.ToString()
            };
            Items.Add(new HistoryRow(r, $"{r.GameName} · {r.CreatedAt:g}", r.Note ?? detail, status,
                r.Status == ChangeStatus.Applied && main.RowFor(r.GameId)?.Adapter is not null));
        }
    }

    [RelayCommand]
    async Task Restore(HistoryRow? row)
    {
        if (row is null) return;
        var game = main.RowFor(row.Record.GameId);
        if (game?.Adapter is null) { Message = "That game is no longer detected, so it cannot be restored from here."; return; }
        if (!MainViewModel.Confirm("Restore settings?", $"Bring back {row.Record.GameName}'s settings from before {row.Record.CreatedAt:g}?", ok: "Restore")) return;
        var r = await Task.Run(() => main.S.Changes.Restore(game.Game, game.Adapter, row.Record));
        if (r.NeedsConfirmation && MainViewModel.Confirm("Settings changed since then", r.Message, ok: "Restore anyway"))
            r = await Task.Run(() => main.S.Changes.Restore(game.Game, game.Adapter, row.Record, force: true));
        Message = r.Message;
        Refresh();
        main.CurrentGame?.Reload();
    }
}

public partial class AboutViewModel : ObservableObject
{
    public string Version => $"Version {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}";
    public string License => "GNU AGPL-3.0 · © 2026 Succuby · free and open source";
    public string Repo => "https://github.com/Succuby/scallywaagh";
    [ObservableProperty] string? updateStatus;
    [ObservableProperty] bool isChecking;

    /// <summary>Only runs when you click it: asks GitHub Releases for a newer version. No background checks, nothing else is sent.</summary>
    [RelayCommand]
    async Task CheckForUpdates()
    {
        IsChecking = true;
        try
        {
            var mgr = new Velopack.UpdateManager(new Velopack.Sources.GithubSource(Repo, null, false));
            if (!mgr.IsInstalled)
            {
                UpdateStatus = "This is the portable copy. Install with ScallyWaagh-Setup.exe for one-click updates, or download new versions from GitHub Releases.";
                return;
            }
            var info = await mgr.CheckForUpdatesAsync();
            if (info is null) { UpdateStatus = "You have the latest version."; return; }
            if (!MainViewModel.Confirm("Update available", $"Version {info.TargetFullRelease.Version} is available. Download and restart now? Your settings, backups and history are kept.", ok: "Update")) return;
            UpdateStatus = "Downloading…";
            await mgr.DownloadUpdatesAsync(info);
            mgr.ApplyUpdatesAndRestart(info);
        }
        catch (Exception ex) { UpdateStatus = $"Could not check for updates: {ex.Message}"; }
        finally { IsChecking = false; }
    }

    [RelayCommand]
    void OpenRepo() => Process.Start(new ProcessStartInfo(Repo) { UseShellExecute = true });
}
