namespace ScallyWaagh.Core;

/// <summary>What a setting does, used by the recommendation rules.</summary>
public enum SettingRole
{
    OutputResolution,
    RenderScale,
    Textures,
    Shadows,
    Reflections,
    AmbientOcclusion,
    AntiAliasing,
    PostProcess,
    EffectsQuality,
    ViewDistance,
    Foliage,
    GlobalIllumination,
    Shading,
    Lighting,
    Detail,
    VSync,
    FpsCap,
    /// <summary>A single visual effect that Personal Preferences may control (motion blur, bloom...).</summary>
    Effect
}

public sealed record SettingOption(string Value, string Label);

/// <summary>One setting a verified adapter can read and write. Options are ordered lowest cost -> highest cost/quality.</summary>
public sealed record SettingDefinition(
    string Id,
    string Label,
    string Description,
    SettingRole Role,
    IReadOnlyList<SettingOption> Options,
    string? EffectId = null,
    string? EffectOnValue = null,
    string? EffectOffValue = null,
    bool AllowsUnlistedCurrentValue = false)
{
    public string LabelFor(string? value)
    {
        if (value is null) return "Not set";
        return Options.FirstOrDefault(o => o.Value == value)?.Label ?? value;
    }

    public bool IsValid(string value) => Options.Any(o => o.Value == value);
}

public sealed record AdapterProbe(bool ConfigFound, string Location, string Message);

/// <summary>Opaque backup data owned by the adapter; serialized into the backup manifest.</summary>
public sealed record AdapterBackup(string Kind, string OriginalLocation, string? BackupFile, string? Sha256, Dictionary<string, string?> Values);

public sealed class AdapterFormatException(string message) : Exception(message);

/// <summary>
/// A versioned, verified adapter for one game. Adapters never write keys they do not declare and fail closed
/// (throw AdapterFormatException) when the config does not look like the verified format.
/// </summary>
public interface IGameAdapter
{
    string AdapterId { get; }
    string AdapterVersion { get; }
    string GameName { get; }
    string VerifiedAgainst { get; }
    IReadOnlyList<string> ProcessNames { get; }
    IReadOnlyList<SettingDefinition> Settings { get; }
    IReadOnlyList<string> Notes { get; }

    bool Matches(GameInstallation game);
    AdapterProbe Probe();
    IReadOnlyDictionary<string, string?> ReadCurrent();
    AdapterBackup CreateBackup(string backupFolder);
    void Write(IReadOnlyDictionary<string, string> changes);
    void Restore(AdapterBackup backup);
    /// <summary>True when the live config no longer matches what we wrote (so automatic revert may be unsafe).</summary>
    string CurrentFingerprint();
}

public interface IAdapterRegistry
{
    IGameAdapter? Resolve(GameInstallation game);
    IReadOnlyList<IGameAdapter> All { get; }
}
