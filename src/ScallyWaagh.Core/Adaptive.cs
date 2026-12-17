namespace ScallyWaagh.Core;

/// <summary>One read-only sample taken while a game runs. Null means "not measurable here" and is never guessed.</summary>
public sealed record MetricSample(
    DateTimeOffset At,
    double? GameCpuPercent,
    double? SystemCpuPercent,
    long? GameRamBytes,
    long? SystemAvailableRamBytes,
    double? GameGpuPercent,
    double? TotalGpuPercent);

public sealed record SessionRecord(
    string Id,
    string GameId,
    string GameName,
    DateTimeOffset Start,
    DateTimeOffset End,
    int SampleCount,
    double? GameCpuAvg,
    double? GameCpuP95,
    double? SystemCpuAvg,
    long? GameRamMax,
    double? GameGpuAvg,
    double? GameGpuP95,
    double? TotalGpuAvg,
    string? DisplayMode,
    int CpuBudget,
    int RamBudget,
    int GpuBudget,
    QualityPreference Preference,
    Tri OnAc,
    string? GameVersion,
    string? SettingsFingerprint,
    long? TotalRamBytes)
{
    public TimeSpan Duration => End - Start;
    public bool LongEnough => Duration >= AdaptiveAdvisor.MinimumSession;
    public string FpsText => "Not measured: reading FPS needs game hooks or admin rights, which ScallyWaagh! does not use.";

    public static SessionRecord From(string gameId, string gameName, DateTimeOffset start, DateTimeOffset end, IReadOnlyList<MetricSample> s,
        GameProfile p, string? display, Tri onAc, string? version, string? fingerprint, long? totalRam)
    {
        static double? Avg(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList(); return l.Count == 0 ? null : Math.Round(l.Average(), 1); }
        static double? P95(IEnumerable<double?> v)
        {
            var l = v.Where(x => x.HasValue).Select(x => x!.Value).OrderBy(x => x).ToList();
            return l.Count == 0 ? null : Math.Round(l[(int)Math.Min(l.Count - 1, Math.Ceiling(l.Count * 0.95) - 1)], 1);
        }
        return new SessionRecord(Guid.NewGuid().ToString("N")[..12], gameId, gameName, start, end, s.Count,
            Avg(s.Select(x => x.GameCpuPercent)), P95(s.Select(x => x.GameCpuPercent)), Avg(s.Select(x => x.SystemCpuPercent)),
            s.Select(x => x.GameRamBytes).Max(), Avg(s.Select(x => x.GameGpuPercent)), P95(s.Select(x => x.GameGpuPercent)), Avg(s.Select(x => x.TotalGpuPercent)),
            display, p.CpuBudget, p.RamBudget, p.GpuBudget, p.Preference, onAc, version, fingerprint, totalRam);
    }
}

public sealed class AdaptiveSettings
{
    /// <summary>Opt-in (PRD FR-05A). Off by default.</summary>
    public bool Enabled { get; set; }
    public int RetentionDays { get; set; } = 30;
}

public sealed record AdaptiveProposal(
    string GameId,
    string SessionId,
    DateTimeOffset CreatedAt,
    Dictionary<string, string> Changes,
    IReadOnlyList<string> Evidence,
    string Direction,
    string Uncertainty);

public sealed record AdaptiveResult(AdaptiveProposal? Proposal, string Explanation);

/// <summary>
/// After-exit advisor (PRD FR-05A). Conservative: one setting, one step, only after a long enough session under the same
/// conditions, never the reverse of its previous change, and with a one-session cooldown after you accept a proposal.
/// </summary>
public static class AdaptiveAdvisor
{
    public static readonly TimeSpan MinimumSession = TimeSpan.FromMinutes(5);

    static readonly SettingRole[] LowerOrder = [SettingRole.GlobalIllumination, SettingRole.Shadows, SettingRole.Reflections, SettingRole.EffectsQuality,
        SettingRole.AmbientOcclusion, SettingRole.PostProcess, SettingRole.Foliage, SettingRole.Lighting];
    static readonly SettingRole[] RaiseOrder = [SettingRole.Textures, SettingRole.AntiAliasing, SettingRole.Shading, SettingRole.Shadows, SettingRole.AmbientOcclusion,
        SettingRole.Reflections, SettingRole.EffectsQuality, SettingRole.GlobalIllumination];
    static readonly SettingRole[] CpuOrder = [SettingRole.ViewDistance, SettingRole.Foliage, SettingRole.Detail];

    public static AdaptiveResult Advise(
        SessionRecord session,
        IReadOnlyList<SettingDefinition> settings,
        IReadOnlyDictionary<string, string?> current,
        GameProfile profile,
        string? currentDisplayMode,
        string? currentVersion,
        string? currentFingerprint,
        AdaptiveProposal? previous,
        DateTimeOffset? lastAccepted)
    {
        if (!session.LongEnough)
            return new(null, $"Session was {session.Duration.TotalMinutes:0} min. At least {MinimumSession.TotalMinutes:0} minutes of play are needed before suggesting anything.");
        if (lastAccepted is DateTimeOffset la && session.Start < la)
            return new(null, "Waiting for one full session with your last accepted change before suggesting another.");
        if (session.DisplayMode != currentDisplayMode)
            return new(null, "The display mode changed since that session, so its measurements no longer apply.");
        if (session.GameVersion != currentVersion)
            return new(null, "The game was updated since that session, so its measurements no longer apply.");
        if (session.SettingsFingerprint is not null && currentFingerprint is not null && session.SettingsFingerprint != currentFingerprint)
            return new(null, "The game's settings changed since that session, so its measurements no longer describe them.");
        if (session.CpuBudget != profile.CpuBudget || session.GpuBudget != profile.GpuBudget)
            return new(null, "Your budget changed since that session. Play once more with the new budget.");

        var evidence = new List<string>
        {
            $"Session {session.Start:g}, {session.Duration.TotalMinutes:0} min, {session.SampleCount} samples.",
            $"Game GPU use: {(session.GameGpuAvg is double g ? $"{g:0}% average, {session.GameGpuP95:0}% at the 95th percentile" : "not available on this PC")} (target {profile.GpuBudget}%).",
            $"Game CPU use: {(session.GameCpuAvg is double c ? $"{c:0}% of all cores average" : "not available")} (target {profile.CpuBudget}%).",
            $"Game memory peak: {Format.Bytes(session.GameRamMax)}" + (session.TotalRamBytes is long t ? $" of {Format.Bytes(t)} ({100.0 * (session.GameRamMax ?? 0) / t:0}%; RAM target {profile.RamBudget}% is a warning only)." : "."),
            $"FPS: {session.FpsText}",
        };
        const string uncertainty = "Based on utilisation only. Frame rate was not measured, so any improvement after this change is an observed correlation, not a guaranteed gain.";

        string? Step(SettingDefinition s, int delta)
        {
            if (!current.TryGetValue(s.Id, out var cur) || cur is null) return null;
            if (profile.CustomOverrides.ContainsKey(s.Id)) return null; // never fight a custom choice
            var idx = s.Options.ToList().FindIndex(o => o.Value == cur);
            var next = idx + delta;
            if (idx < 0 || next < 0 || next >= s.Options.Count) return null;
            // The previous proposal just moved this setting here: leave it alone this time to avoid see-sawing.
            if (previous is not null && previous.Changes.TryGetValue(s.Id, out var prevValue) && prevValue == cur) return null;
            return s.Options[next].Value;
        }

        AdaptiveResult? Try(IEnumerable<SettingRole> order, int delta, string direction, string why)
        {
            foreach (var role in order)
                foreach (var s in settings.Where(x => x.Role == role))
                    if (Step(s, delta) is { } v)
                        return new(new AdaptiveProposal(session.GameId, session.Id, DateTimeOffset.Now, new() { [s.Id] = v },
                            [.. evidence, $"Proposal: {s.Label} {s.LabelFor(current[s.Id])} → {s.LabelFor(v)}."], direction, uncertainty), why);
            return null;
        }

        if (session.GameGpuAvg is double gpu && gpu > profile.GpuBudget + 10)
            return Try(LowerOrder, -1, "Lower GPU load; small visual change", $"GPU use averaged {gpu:0}%, above your {profile.GpuBudget}% target.")
                   ?? new(null, "GPU use was above target, but every expensive setting is already at its lowest or set by you.");
        if (session.GameCpuAvg is double cpu && cpu > profile.CpuBudget + 10)
            return Try(CpuOrder, -1, "Lower CPU load; less distant detail", $"CPU use averaged {cpu:0}%, above your {profile.CpuBudget}% target.")
                   ?? new(null, "CPU use was above target, but CPU-heavy settings are already at their lowest or set by you.");
        if (session.GameGpuAvg is double low && low < profile.GpuBudget - 25)
            return Try(RaiseOrder, +1, "Better visuals; more GPU load", $"GPU use averaged {low:0}%, well under your {profile.GpuBudget}% target, so there is room for more detail.")
                   ?? new(null, "There is GPU headroom, and quality settings are already at their highest.");
        if (session.GameGpuAvg is null && session.GameCpuAvg is null)
            return new(null, "Windows did not provide usage data for this game, so no suggestion is made.");
        return new(null, "Usage stayed close to your targets. No change suggested.");
    }
}

/// <summary>Local storage of sessions and proposals with retention (PRD FR-05A). Nothing is uploaded.</summary>
public sealed class SessionStore(AppPaths paths)
{
    readonly object _gate = new();
    string SessionsFile => Path.Combine(paths.Root, "sessions.json");
    string ProposalsFile => Path.Combine(paths.Root, "proposals.json");

    public List<SessionRecord> Sessions() { lock (_gate) { try { return Json.Read<List<SessionRecord>>(SessionsFile) ?? []; } catch { return []; } } }
    public Dictionary<string, AdaptiveProposal> Proposals() { lock (_gate) { try { return Json.Read<Dictionary<string, AdaptiveProposal>>(ProposalsFile) ?? []; } catch { return []; } } }

    public void Add(SessionRecord s, int retentionDays)
    {
        lock (_gate)
        {
            var all = Sessions();
            all.Add(s);
            var cutoff = DateTimeOffset.Now.AddDays(-Math.Max(1, retentionDays));
            Json.WriteAtomic(SessionsFile, all.Where(x => x.End >= cutoff).OrderByDescending(x => x.End).ToList());
        }
    }

    public void SetProposal(string gameId, AdaptiveProposal? p)
    {
        lock (_gate)
        {
            var all = Proposals();
            if (p is null) all.Remove(gameId); else all[gameId] = p;
            Json.WriteAtomic(ProposalsFile, all);
        }
    }

    public void Prune(int retentionDays)
    {
        lock (_gate)
        {
            var cutoff = DateTimeOffset.Now.AddDays(-Math.Max(1, retentionDays));
            var all = Sessions();
            if (all.Any(x => x.End < cutoff)) Json.WriteAtomic(SessionsFile, all.Where(x => x.End >= cutoff).ToList());
        }
    }

    public void DeleteAll()
    {
        lock (_gate)
        {
            try { File.Delete(SessionsFile); } catch { }
            try { File.Delete(ProposalsFile); } catch { }
        }
    }
}
