namespace ScallyWaagh.Core;

public enum QualityPreference { Performance, Balanced, Quality }

public static class Budgets
{
    public static readonly IReadOnlyList<int> Allowed = [25, 50, 75, 100];
    public const int Default = 75;

    public static int Validate(int value) => Allowed.Contains(value) ? value : Default;
}

/// <summary>Per-game choices, persisted. Budgets are soft targets, never hard caps.</summary>
public sealed class GameProfile
{
    public int OverallBudget { get; set; } = Budgets.Default;
    public int CpuBudget { get; set; } = Budgets.Default;
    public int RamBudget { get; set; } = Budgets.Default;
    public int GpuBudget { get; set; } = Budgets.Default;
    public bool AdvancedOpen { get; set; }
    public QualityPreference Preference { get; set; } = QualityPreference.Balanced;
    public int? TargetFps { get; set; }
    public string? SelectedDisplay { get; set; }
    /// <summary>settingId -> value chosen on the Custom tab. Survives preset changes.</summary>
    public Dictionary<string, string> CustomOverrides { get; set; } = [];
    public DateTimeOffset? LastApplied { get; set; }
    public string? LastBackupId { get; set; }
    /// <summary>When an adaptive proposal was last accepted; the next one waits for a session after this.</summary>
    public DateTimeOffset? LastAdaptiveAccepted { get; set; }
    /// <summary>Settings the last accepted adaptive proposal changed.</summary>
    public Dictionary<string, string> LastAdaptiveChanges { get; set; } = [];

    public bool AdvancedDiffers => CpuBudget != OverallBudget || RamBudget != OverallBudget || GpuBudget != OverallBudget;

    public void SetOverall(int value)
    {
        OverallBudget = CpuBudget = RamBudget = GpuBudget = Budgets.Validate(value);
    }

    public void Normalize()
    {
        OverallBudget = Budgets.Validate(OverallBudget);
        CpuBudget = Budgets.Validate(CpuBudget);
        RamBudget = Budgets.Validate(RamBudget);
        GpuBudget = Budgets.Validate(GpuBudget);
        CustomOverrides ??= [];
    }
}

public sealed class AppState
{
    public int SchemaVersion { get; set; } = 1;
    public PersonalPreferences Preferences { get; set; } = new();
    public Dictionary<string, GameProfile> Profiles { get; set; } = [];
    public List<GameInstallation> ManualGames { get; set; } = [];
    public List<string> ScanFolders { get; set; } = [];
    public bool ScanDefaultGameFolders { get; set; } = true;
    public string? LastOpenedGameId { get; set; }
    public CleanupSettings Cleanup { get; set; } = new();
    public AdaptiveSettings Adaptive { get; set; } = new();
    public bool OnboardingDone { get; set; }
    /// <summary>Game versions seen at last scan, to spot updates that make stale recommendations or backups.</summary>
    public Dictionary<string, string> KnownVersions { get; set; } = [];

    public GameProfile ProfileFor(string gameId)
    {
        if (!Profiles.TryGetValue(gameId, out var p))
        {
            p = new GameProfile();
            Profiles[gameId] = p;
        }
        p.Normalize();
        return p;
    }
}
