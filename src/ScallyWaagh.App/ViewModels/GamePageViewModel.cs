using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScallyWaagh.Changes;
using ScallyWaagh.Core;

namespace ScallyWaagh.App;

public sealed record RecRow(string Label, string Current, string Proposed, string Reason, string SourceText, bool IsChange);
public sealed record Fact(string Label, string Value);
public sealed record PrefLine(string Effect, string Choice, string Status);

public partial class CustomSettingViewModel : ObservableObject
{
    readonly Action<CustomSettingViewModel> _changed;
    bool _ready;

    public SettingDefinition Def { get; }
    public string Label => Def.Label;
    public string Description => Def.Description;
    public List<SettingOption> Options { get; }
    [ObservableProperty] SettingOption? selected;
    [ObservableProperty] bool isOverridden;
    public string CurrentText { get; }

    public CustomSettingViewModel(SettingDefinition def, string? current, string? value, bool overridden, Action<CustomSettingViewModel> changed)
    {
        Def = def;
        _changed = changed;
        Options = def.Options.ToList();
        if (current is not null && !def.IsValid(current))
            Options.Insert(0, new SettingOption(current, $"{GamePageViewModel.Pretty(def, current)} (current)"));
        selected = Options.FirstOrDefault(o => o.Value == value) ?? Options.FirstOrDefault(o => o.Value == current);
        isOverridden = overridden;
        CurrentText = $"Now: {GamePageViewModel.Pretty(def, current)}";
        _ready = true;
    }

    partial void OnSelectedChanged(SettingOption? value)
    {
        if (_ready) _changed(this);
    }
}

public partial class GamePageViewModel : ObservableObject
{
    readonly MainViewModel _main;
    readonly Services S;
    bool _loading;
    IReadOnlyDictionary<string, string?> _current = new Dictionary<string, string?>();
    Recommendation? _rec;
    string? _readError;

    public GameRowViewModel Row { get; }
    public GameInstallation Game => Row.Game;
    public GameProfile Profile { get; }
    public bool IsSupported => Row.IsSupported;
    public string Title => Game.Name;
    public string SourceText => $"{Game.Source}  ·  {Log.Redact(Game.InstallPath)}";
    public string StatusText => Row.StatusText;
    public string StatusDetail => Row.StatusDetail;
    public string? AdapterText => Row.Adapter is null ? null : $"Adapter {Row.Adapter.AdapterId} v{Row.Adapter.AdapterVersion}, verified against {Row.Adapter.VerifiedAgainst}";

    public const string Disclaimer = "Visual fidelity is the priority. ScallyWaagh! keeps your Windows desktop resolution as the game's output in every resource mode. Internal rendering or upscaling may differ and is always shown clearly. Resource percentages are targets, not hard limits.";
    public string DisclaimerText => Disclaimer;

    [ObservableProperty] bool isRunning;
    [ObservableProperty] int selectedTab;
    [ObservableProperty] int overallBudget;
    [ObservableProperty] int cpuBudget;
    [ObservableProperty] int ramBudget;
    [ObservableProperty] int gpuBudget;
    [ObservableProperty] bool advancedOpen;
    [ObservableProperty] QualityPreference preference;
    [ObservableProperty] DisplayInfo? selectedDisplay;
    [ObservableProperty] string? message;
    [ObservableProperty] bool messageIsError;
    [ObservableProperty] int changeCount;
    [ObservableProperty] string applyBlockedReason = "";
    [ObservableProperty] string advancedNote = "";
    [ObservableProperty] string confidence = "";
    [ObservableProperty] string displayContext = "";
    [ObservableProperty] string backupStatus = "";
    [ObservableProperty] string preferencesSummary = "";
    [ObservableProperty] bool isBusy;

    public ObservableCollection<RecRow> Rows { get; } = [];
    public ObservableCollection<CustomSettingViewModel> Custom { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public ObservableCollection<string> Notes { get; } = [];
    public ObservableCollection<string> Guidance { get; } = [];
    public ObservableCollection<Fact> DisplayFacts { get; } = [];
    public ObservableCollection<PrefLine> PrefLines { get; } = [];
    public ObservableCollection<BackupRecord> HistoryItems { get; } = [];
    public ObservableCollection<DisplayInfo> Displays { get; } = [];
    public ObservableCollection<ExceptionViewModel> Exceptions { get; } = [];
    public ObservableCollection<string> ProposalEvidence { get; } = [];
    public ObservableCollection<string> KeepOpen { get; } = [];

    [ObservableProperty] string upscalerText = "Checking the game's files…";
    [ObservableProperty] string? versionWarning;
    [ObservableProperty] string adaptiveStatus = "";
    [ObservableProperty] string? proposalTitle;
    [ObservableProperty] string? proposalUncertainty;
    [ObservableProperty] string newKeepApp = "";
    [ObservableProperty] bool exceptionsOpen;
    AdaptiveProposal? _proposal;
    IReadOnlyList<string> _usableUpscalers = [];
    public bool HasProposal => _proposal is not null;

    public GamePageViewModel(MainViewModel main, GameRowViewModel row)
    {
        _main = main;
        S = main.S;
        Row = row;
        Profile = S.State.ProfileFor(row.Game.Id);
        _loading = true;
        overallBudget = Profile.OverallBudget;
        cpuBudget = Profile.CpuBudget;
        ramBudget = Profile.RamBudget;
        gpuBudget = Profile.GpuBudget;
        advancedOpen = Profile.AdvancedOpen;
        preference = Profile.Preference;
        isRunning = row.IsRunning;
        _loading = false;
        BuildExceptions();
        foreach (var k in S.State.Cleanup.PerGameKeep.GetValueOrDefault(row.Game.Id) ?? []) KeepOpen.Add(k);
        OnSystemChanged();
        _ = DetectUpscalersAsync();
    }

    public void OnSystemChanged()
    {
        _loading = true;
        Displays.Clear();
        foreach (var d in _main.Snapshot.Displays) Displays.Add(d);
        SelectedDisplay = Displays.FirstOrDefault(d => d.DeviceName == Profile.SelectedDisplay) ?? _main.Snapshot.PrimaryDisplay;
        _loading = false;
        Reload();
    }

    /// <summary>Re-reads the game's real settings, then rebuilds every panel.</summary>
    public void Reload()
    {
        _readError = null;
        if (Row.Adapter is not null && IsSupported)
        {
            try { _current = Row.Adapter.ReadCurrent(); }
            catch (Exception ex) { _readError = ex.Message; _current = new Dictionary<string, string?>(); }
        }
        Notes.Clear();
        foreach (var n in Row.Adapter?.Notes ?? []) Notes.Add(n);
        if (_readError is not null) Notes.Insert(0, $"Could not read settings safely: {_readError}. Apply is disabled.");
        RefreshHistory();
        RefreshAdaptive();
        var lastApplied = HistoryItems.FirstOrDefault(r => r.Status == ChangeStatus.Applied);
        VersionWarning = lastApplied?.GameVersion is string v && Game.Version is string now && v != now
            ? $"{Game.Name} was updated (build {v} → {now}) since ScallyWaagh! last applied changes. Restore still works if the settings file was not rewritten; check the preview before applying again."
            : Row.UpdatedSinceLastScan ? $"{Game.Name} was updated since the last scan. Recommendations were rebuilt from its current settings." : null;
        Recompute();
    }

    public void SyncRunning()
    {
        if (IsRunning != Row.IsRunning) IsRunning = Row.IsRunning;
    }

    partial void OnIsRunningChanged(bool value) => UpdateApplyState();

    public void Recompute()
    {
        var display = SelectedDisplay;
        Warnings.Clear();
        Rows.Clear();
        Custom.Clear();
        Guidance.Clear();
        _rec = null;

        if (IsSupported && Row.Adapter is not null && _readError is null)
        {
            _rec = S.Engine.Recommend(new RecommendationInput(Game, Row.Adapter.Settings, _current, Profile, S.State.Preferences, _main.Snapshot, display));
            foreach (var i in _rec.Items)
            {
                var src = i.Source switch
                {
                    RecommendationSource.Preference => "Your preference",
                    RecommendationSource.Custom => "Custom",
                    RecommendationSource.Automatic => "Recommended (estimated)",
                    _ => "No change"
                };
                Rows.Add(new RecRow(i.Setting.Label, Pretty(i.Setting, i.Current), Pretty(i.Setting, i.Proposed), i.Reason, src, i.IsChange));
                Custom.Add(new CustomSettingViewModel(i.Setting, i.Current, i.Proposed,
                    Profile.CustomOverrides.ContainsKey(i.Setting.Id), OnCustomChanged));
            }
            foreach (var w in _rec.Warnings) Warnings.Add(w);
            Confidence = _rec.Confidence;
            DisplayContext = _rec.DisplayContext;
            ChangeCount = _rec.Changes.Count;
        }
        else
        {
            foreach (var g in ManualGuidance.For(Game, Profile, S.State.Preferences, display, _usableUpscalers)) Guidance.Add(g);
            Confidence = "Manual guidance: nothing is changed automatically for this game.";
            DisplayContext = display?.Current is null ? "Desktop display mode: Unknown" : $"Desktop display mode: {display.Current} on {display.Title}";
            ChangeCount = 0;
            if (display?.Current is DisplayMode d && display.RefreshRatesAtCurrentResolution.DefaultIfEmpty(0).Max() is int best && best > d.RefreshHz)
                Warnings.Add($"Your desktop runs at {d.RefreshHz} Hz, but this display also offers {best} Hz at {d.Resolution}. Change it in Windows Settings > System > Display > Advanced display if you want it; ScallyWaagh! never changes it for you.");
        }

        AdvancedNote = Profile.AdvancedDiffers
            ? $"Custom mix: CPU {Profile.CpuBudget}%, RAM {Profile.RamBudget}%, GPU {Profile.GpuBudget}% (differs from the {Profile.OverallBudget}% preset)."
            : $"All three follow the {Profile.OverallBudget}% preset.";

        BuildDisplayFacts(display);
        BuildPreferenceLines();
        UpdateApplyState();
    }

    internal static string Pretty(SettingDefinition def, string? v)
    {
        var label = def.LabelFor(v);
        if (label != v || v is null) return label;
        if (def.Role == SettingRole.RenderScale && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return $"{d:0.#}%";
        if (def.Role == SettingRole.FpsCap && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f <= 0 ? "Unlimited" : $"{f:0} FPS";
        return v;
    }

    void BuildDisplayFacts(DisplayInfo? display)
    {
        DisplayFacts.Clear();
        var desktop = display?.Current;
        DisplayFacts.Add(new("Desktop display mode", desktop?.ToString() ?? "Unknown"));
        DisplayFacts.Add(new("Native / preferred mode", display?.Preferred?.ToString() ?? "Unknown"));

        string output = "Unknown (no verified adapter)", render = "Unknown", recon = "Unknown", limit = "None detected";
        if (_rec is not null)
        {
            var res = _rec.Items.FirstOrDefault(i => i.Setting.Role == SettingRole.OutputResolution);
            var scale = _rec.Items.FirstOrDefault(i => i.Setting.Role == SettingRole.RenderScale);
            var outValue = res?.Proposed ?? res?.Current;
            output = outValue ?? "Follows the desktop (borderless) or not stored";
            if (scale?.Proposed is string sv && double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) && outValue is not null)
            {
                var parts = outValue.Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
                    render = $"{(int)(w * pct / 100)}x{(int)(h * pct / 100)} ({pct:0.#}% of output)";
                recon = pct >= 99.9 ? "None: native rendering" : "The game's own upscaler (method not verified). Not native resolution.";
            }
            else { render = "Same as output"; recon = "None reported"; }
            if (desktop is not null && outValue is not null && outValue != desktop.Resolution)
                limit = res is not null && !res.Setting.IsValid(desktop.Resolution)
                    ? "This game's verified options do not include your desktop mode. ScallyWaagh! will maximise its available image quality."
                    : $"Output differs from the desktop until you apply ({outValue} now).";
        }
        DisplayFacts.Add(new("Game output mode", output));
        DisplayFacts.Add(new("Internal render mode", render));
        DisplayFacts.Add(new("Reconstruction method", recon));
        DisplayFacts.Add(new("Fidelity limitation", limit));
        DisplayFacts.Add(new("Refresh rates at this resolution", display is null ? "Unknown" : string.Join(", ", display.RefreshRatesAtCurrentResolution.Select(r => $"{r} Hz"))));
        DisplayFacts.Add(new("HDR", display is null ? "Unknown" : $"Supported: {Format.Tri(display.HdrSupported)} · On in Windows: {Format.Tri(display.HdrEnabled)}"));
        DisplayFacts.Add(new("Variable refresh (VRR)", "Unknown: Windows does not report it reliably"));
        DisplayFacts.Add(new("Upscalers / frame generation", UpscalerText));
    }

    void BuildPreferenceLines()
    {
        PrefLines.Clear();
        var parts = new List<string>();
        foreach (var e in EffectCatalog.All)
        {
            var (choice, exception) = S.State.Preferences.Effective(Game.Id, e.Id);
            if (choice == EffectChoice.NoPreference) continue;
            var want = choice == EffectChoice.AlwaysOff ? "Off" : "On";
            var setting = Row.Adapter?.Settings.FirstOrDefault(s => s.EffectId == e.Id);
            string status;
            if (!IsSupported || Row.Adapter is null) status = "Manual only";
            else if (setting is null) status = "Manual only (set it in the game's options)";
            else
            {
                _current.TryGetValue(setting.Id, out var cur);
                var target = choice == EffectChoice.AlwaysOff ? setting.EffectOffValue : setting.EffectOnValue;
                status = cur is null ? "Not available in this game" : cur == target ? "Applied" : "Pending: shown in Apply Changes";
            }
            if (Profile.CustomOverrides.ContainsKey(setting?.Id ?? "")) status += " · custom override for this game";
            PrefLines.Add(new PrefLine(e.Label, want + (exception ? " (this game only)" : ""), status));
            parts.Add($"{e.Label} {want.ToLowerInvariant()}");
        }
        PreferencesSummary = parts.Count == 0
            ? "No Personal Preferences set. Set them once in Settings to apply to every game."
            : $"From Personal Preferences: {string.Join(", ", parts)}.";
    }

    void UpdateApplyState()
    {
        ApplyBlockedReason =
            !IsSupported ? "Apply is off: there is no verified adapter for this game, so follow the checklist in the game's own options." :
            _readError is not null ? "Apply is off: the settings could not be read safely." :
            IsRunning ? $"Apply is off: {Game.Name} is running. Close the game first; ScallyWaagh! never edits a running game." :
            ChangeCount == 0 ? "Nothing to apply: the game already matches." : "";
        ApplyChangesCommand.NotifyCanExecuteChanged();
        RestoreOriginalCommand.NotifyCanExecuteChanged();
    }

    bool CanApply() => IsSupported && !IsRunning && ChangeCount > 0 && _readError is null && !IsBusy;
    bool CanRestore() => IsSupported && !IsRunning && !IsBusy;

    void RefreshHistory()
    {
        HistoryItems.Clear();
        foreach (var r in S.History.ForGame(Game.Id)) HistoryItems.Add(r);
        var last = HistoryItems.FirstOrDefault(r => r.Status == ChangeStatus.Applied);
        BackupStatus = HistoryItems.Count == 0
            ? "No changes made by ScallyWaagh! yet. A backup is made before every change."
            : last is null ? $"{HistoryItems.Count} backup(s). Last change was reverted."
            : $"Last applied {last.CreatedAt:g}. Backup saved; Restore Original brings back the settings from before the first change.";
    }

    // ---- budget and preference changes ----

    partial void OnOverallBudgetChanged(int value)
    {
        if (_loading || value == Profile.OverallBudget) return;
        if (Profile.CustomOverrides.Count > 0 &&
            !MainViewModel.Confirm("Keep your custom settings?",
                $"You have {Profile.CustomOverrides.Count} custom setting(s) for {Game.Name}. Switching to the {value}% preset keeps them unless you replace them.",
                Profile.CustomOverrides.Keys.Select(k => Row.Adapter?.Settings.FirstOrDefault(s => s.Id == k)?.Label ?? k),
                ok: "Keep my custom settings", cancel: "Replace with preset"))
        {
            Profile.CustomOverrides.Clear();
        }
        Profile.SetOverall(value);
        _loading = true;
        CpuBudget = RamBudget = GpuBudget = value;
        _loading = false;
        Save();
    }

    partial void OnCpuBudgetChanged(int value) { if (!_loading) { Profile.CpuBudget = Budgets.Validate(value); Save(); } }
    partial void OnRamBudgetChanged(int value) { if (!_loading) { Profile.RamBudget = Budgets.Validate(value); Save(); } }
    partial void OnGpuBudgetChanged(int value) { if (!_loading) { Profile.GpuBudget = Budgets.Validate(value); Save(); } }
    partial void OnPreferenceChanged(QualityPreference value) { if (!_loading) { Profile.Preference = value; Save(); } }
    partial void OnAdvancedOpenChanged(bool value) { if (!_loading) { Profile.AdvancedOpen = value; S.Save(); } }

    partial void OnSelectedDisplayChanged(DisplayInfo? value)
    {
        if (_loading || value is null) return;
        Profile.SelectedDisplay = value.DeviceName;
        Save();
    }

    void Save()
    {
        S.Save();
        Recompute();
    }

    void OnCustomChanged(CustomSettingViewModel c)
    {
        if (c.Selected is null) return;
        Profile.CustomOverrides[c.Def.Id] = c.Selected.Value;
        S.Save();
        // Rebuild the diff but keep the Custom tab's controls in place so keyboard focus is not lost.
        var keep = Custom.ToList();
        Recompute();
        Custom.Clear();
        foreach (var k in keep)
        {
            k.IsOverridden = Profile.CustomOverrides.ContainsKey(k.Def.Id);
            Custom.Add(k);
        }
    }

    async Task DetectUpscalersAsync()
    {
        var path = Game.InstallPath;
        var gpu = _main.Snapshot.PrimaryGpu;
        var found = await Task.Run(() => UpscalerDetector.Detect(path));
        _usableUpscalers = UpscalerDetector.Usable(found, gpu);
        UpscalerText = !found.Any && !found.DlssFrameGen && !found.FsrFrameGen
            ? "None found in the game's files (the game may still have its own built-in upscaler)."
            : $"In the game's files: {string.Join(", ", found.Names())}. Usable on {gpu?.Name ?? "your GPU"}: {(_usableUpscalers.Count == 0 ? "none confirmed" : string.Join(", ", _usableUpscalers))}.";
        Recompute();
    }

    void BuildExceptions()
    {
        Exceptions.Clear();
        foreach (var e in EffectCatalog.All)
        {
            var map = S.State.Preferences.PerGame.GetValueOrDefault(Game.Id);
            var choice = map is not null && map.TryGetValue(e.Id, out var c) ? c.ToString() : "Global";
            Exceptions.Add(new ExceptionViewModel(e, choice, S.State.Preferences.GlobalChoice(e.Id), OnExceptionChanged));
        }
    }

    void OnExceptionChanged(ExceptionViewModel x)
    {
        var map = S.State.Preferences.PerGame.TryGetValue(Game.Id, out var m) ? m : S.State.Preferences.PerGame[Game.Id] = [];
        if (x.Choice == "Global") map.Remove(x.Info.Id);
        else map[x.Info.Id] = Enum.Parse<EffectChoice>(x.Choice);
        if (map.Count == 0) S.State.Preferences.PerGame.Remove(Game.Id);
        S.Save();
        Recompute();
    }

    void RefreshAdaptive()
    {
        ProposalEvidence.Clear();
        _proposal = null;
        var on = S.State.Adaptive.Enabled;
        var last = S.Sessions.Sessions().Where(s => s.GameId == Game.Id).OrderByDescending(s => s.End).FirstOrDefault();
        var p = S.Sessions.Proposals().GetValueOrDefault(Game.Id);
        if (p is not null && Row.Adapter is not null && p.Changes.Keys.All(k => Row.Adapter.Settings.Any(s => s.Id == k))
            && !p.Changes.All(c => _current.TryGetValue(c.Key, out var v) && v == c.Value))
        {
            _proposal = p;
            ProposalTitle = $"Suggested for your next session: {p.Direction}";
            ProposalUncertainty = p.Uncertainty;
            foreach (var e in p.Evidence) ProposalEvidence.Add(e);
        }
        else { ProposalTitle = null; ProposalUncertainty = null; }
        AdaptiveStatus = !on
            ? "Adaptive optimization is off. Turn it on in Settings to get suggestions based on how this game actually runs."
            : last is null ? "On. Measurements start the next time you play (read-only). Sessions under 5 minutes are not used."
            : $"Last session {last.Start:g}, {last.Duration.TotalMinutes:0} min: GPU {(last.GameGpuAvg is double g ? $"{g:0}%" : "unknown")}, CPU {(last.GameCpuAvg is double c ? $"{c:0}%" : "unknown")}, memory peak {Format.Bytes(last.GameRamMax)}. FPS not measured."
              + (last.LongEnough ? "" : " Too short for a suggestion.");
        OnPropertyChanged(nameof(HasProposal));
    }

    [RelayCommand]
    void UseProposal()
    {
        if (_proposal is null) return;
        foreach (var (k, v) in _proposal.Changes) Profile.CustomOverrides[k] = v;
        Profile.LastAdaptiveAccepted = DateTimeOffset.Now;
        Profile.LastAdaptiveChanges = new(_proposal.Changes);
        S.Save();
        Recompute();
        Show("Suggestion added to the preview as a custom choice. Review it and press Apply Changes (a backup is made first). The next suggestion waits for one more session.", false);
    }

    [RelayCommand]
    void DismissProposal()
    {
        S.Sessions.SetProposal(Game.Id, null);
        RefreshAdaptive();
    }

    [RelayCommand]
    void Launch() => _main.LaunchCommand.Execute(Row);

    [RelayCommand]
    void AddKeep()
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(NewKeepApp.Trim());
        if (name.Length == 0) return;
        var set = S.State.Cleanup.PerGameKeep.TryGetValue(Game.Id, out var s) ? s : S.State.Cleanup.PerGameKeep[Game.Id] = new(StringComparer.OrdinalIgnoreCase);
        if (set.Add(name)) KeepOpen.Add(name);
        NewKeepApp = "";
        S.Save();
    }

    [RelayCommand]
    void RemoveKeep(string? name)
    {
        if (name is null) return;
        if (S.State.Cleanup.PerGameKeep.TryGetValue(Game.Id, out var s)) s.Remove(name);
        KeepOpen.Remove(name);
        S.Save();
    }

    // ---- footer actions ----

    [RelayCommand(CanExecute = nameof(CanApply))]
    async Task ApplyChanges()
    {
        Reload(); // fresh read right before planning
        if (_rec is null || !CanApply()) { Show(ApplyBlockedReason, true); return; }
        var changes = _rec.Changes;
        var lines = _rec.Items.Where(i => i.IsChange).Select(i => $"{i.Setting.Label}:  {Pretty(i.Setting, i.Current)}  →  {Pretty(i.Setting, i.Proposed)}");
        if (!MainViewModel.Confirm($"Apply {changes.Count} change(s) to {Game.Name}?",
                "A backup is saved first. The game must stay closed while ScallyWaagh! writes. You can restore the original settings at any time.",
                lines, ok: "Apply Changes")) return;

        IsBusy = true;
        UpdateApplyState();
        var adapter = Row.Adapter!;
        var result = await Task.Run(() => S.Changes.Apply(Game, adapter, changes));
        IsBusy = false;
        if (result.Success) { Profile.LastApplied = DateTimeOffset.Now; Profile.LastBackupId = result.Record?.Id; S.Save(); }
        Reload();
        Show(result.Message, !result.Success);
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    async Task RestoreOriginal()
    {
        var original = S.Changes.Original(Game.Id);
        if (original is null) { Show("Nothing to restore: ScallyWaagh! has not changed this game's settings.", false); return; }
        await RestoreRecord(original);
    }

    [RelayCommand]
    async Task RestoreRecord(BackupRecord? record)
    {
        if (record is null || Row.Adapter is null) return;
        if (!MainViewModel.Confirm("Restore settings?", $"Bring back {Game.Name}'s settings as they were before the change on {record.CreatedAt:g}?",
                record.Before.Where(b => record.Applied.ContainsKey(b.Key))
                    .Select(b => $"{record.Labels.GetValueOrDefault(b.Key, b.Key)}: back to {Row.Adapter.Settings.FirstOrDefault(s => s.Id == b.Key)?.LabelFor(b.Value) ?? b.Value}"),
                ok: "Restore")) return;
        IsBusy = true;
        var adapter = Row.Adapter;
        var result = await Task.Run(() => S.Changes.Restore(Game, adapter, record));
        if (result.NeedsConfirmation && MainViewModel.Confirm("Settings changed since then", result.Message, ok: "Restore anyway"))
            result = await Task.Run(() => S.Changes.Restore(Game, adapter, record, force: true));
        IsBusy = false;
        Reload();
        _main.History.Refresh();
        Show(result.Message, !result.Success);
    }

    [RelayCommand]
    void ResetToRecommended()
    {
        if (Profile.CustomOverrides.Count == 0) { Show("Already showing the recommended settings.", false); return; }
        if (!MainViewModel.Confirm("Reset to recommended?", $"Remove your {Profile.CustomOverrides.Count} custom setting(s) for {Game.Name}? Nothing is written to the game until you apply.", ok: "Reset")) return;
        Profile.CustomOverrides.Clear();
        Save();
        Show("Custom settings removed. The preview shows the recommendation again.", false);
    }

    [RelayCommand]
    void Back() => _main.NavigateCommand.Execute("library");

    [RelayCommand]
    void RefreshGame() => Reload();

    void Show(string text, bool error)
    {
        Message = text;
        MessageIsError = error;
    }
}

public partial class ExceptionViewModel : ObservableObject
{
    readonly Action<ExceptionViewModel> _changed;
    public EffectInfo Info { get; }
    public string Label => Info.Label;
    public List<SettingOption> Options { get; }
    [ObservableProperty] SettingOption selected;
    public string Choice => Selected.Value;

    public ExceptionViewModel(EffectInfo info, string choice, EffectChoice global, Action<ExceptionViewModel> changed)
    {
        Info = info;
        _changed = changed;
        var g = global switch { EffectChoice.AlwaysOff => "off", EffectChoice.AlwaysOn => "on", _ => "no preference" };
        Options = [new("Global", $"Use global ({g})"), new("AlwaysOff", "Off for this game"), new("AlwaysOn", "On for this game")];
        selected = Options.FirstOrDefault(o => o.Value == choice) ?? Options[0];
    }

    partial void OnSelectedChanged(SettingOption value) => _changed(this);
}
